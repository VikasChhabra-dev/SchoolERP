using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>
/// Parent-teacher meetings. A parent asks one of their child's teachers for a time (or a teacher invites a parent of a
/// student they teach); the other side confirms, proposes another time or declines. Either can cancel before it starts;
/// the teacher records notes afterwards, which the parent can read.
/// </summary>
public sealed class MeetingService(IAppDbContext db, CommunicationAccess access, NotificationQueue notices, IClock clock)
{
    private sealed record Party(Guid ParentId, Guid ParentUserId, Guid TeacherId, Guid TeacherUserId);

    public async Task<MeetingView> RequestAsync(RequestMeetingRequest req, CancellationToken ct)
    {
        access.EnsureSend();
        var now = clock.UtcNow;
        var at = DateTime.SpecifyKind(req.ScheduledAt.ToUniversalTime(), DateTimeKind.Utc);
        if (at < now.AddHours(1)) throw new BusinessRuleException("Choose a time at least an hour from now.");
        if (at > now.AddDays(60)) throw new BusinessRuleException("Choose a time within the next 60 days.");
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var section = await db.StudentEnrollments.Where(e => e.StudentId == req.StudentId && e.IsCurrent && e.AcademicSessionId == session).Select(e => (Guid?)e.SectionId).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Student");
        Guid parentId, teacherId;
        if (await access.ParentIdAsync(ct) is { } myParent && req.TeacherId is { } tid && req.ParentId is null)
        {
            if (!await db.ParentStudentMappings.AnyAsync(m => m.ParentId == myParent && m.StudentId == req.StudentId, ct)) throw new NotFoundException("Student");
            var teaches = await db.TeacherAssignments.AnyAsync(a => a.TeacherId == tid && a.SectionId == section, ct) || await db.Sections.AnyAsync(s => s.Id == section && s.ClassTeacherId == tid, ct);
            if (!teaches) throw new BusinessRuleException("Choose one of your child's teachers.");
            parentId = myParent; teacherId = tid;
        }
        else if (await access.TeacherIdAsync(ct) is { } myTeacher && req.ParentId is { } pid)
        {
            var teaches = await db.TeacherAssignments.AnyAsync(a => a.TeacherId == myTeacher && a.SectionId == section, ct) || await db.Sections.AnyAsync(s => s.Id == section && s.ClassTeacherId == myTeacher, ct);
            if (!teaches) throw new BusinessRuleException("You can invite parents of students you teach.");
            if (!await db.ParentStudentMappings.AnyAsync(m => m.ParentId == pid && m.StudentId == req.StudentId, ct)) throw new BusinessRuleException("That parent isn't linked to this student.");
            parentId = pid; teacherId = myTeacher;
        }
        else throw new BusinessRuleException("A parent chooses a teacher; a teacher chooses a parent.");

        var party = await PartyAsync(parentId, teacherId, ct);
        await CheckFreeAsync(teacherId, at, req.DurationMinutes, null, ct);
        var me = access.UserId;
        var m = new ParentTeacherMeeting
        {
            StudentId = req.StudentId, ParentId = parentId, TeacherId = teacherId, ScheduledAt = at, DurationMinutes = req.DurationMinutes, Mode = req.Mode,
            Agenda = string.IsNullOrWhiteSpace(req.Agenda) ? null : req.Agenda.Trim(), Status = "Requested", RequestedByUserId = me,
            AwaitingUserId = me == party.ParentUserId ? party.TeacherUserId : party.ParentUserId
        };
        db.ParentTeacherMeetings.Add(m);
        await NotifyAsync(m, m.AwaitingUserId!.Value, "MEETING_REQUESTED", "Meeting request", "मुलाकात का अनुरोध", ct);
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([m.Id], ct))[0];
    }

    public async Task<MeetingView> RespondAsync(Guid id, RespondMeetingRequest req, CancellationToken ct)
    {
        access.EnsureSend();
        var m = await db.ParentTeacherMeetings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Meeting");
        var party = await PartyAsync(m.ParentId, m.TeacherId, ct);
        var me = access.UserId;
        if (me != party.ParentUserId && me != party.TeacherUserId) throw new NotFoundException("Meeting");
        var other = me == party.ParentUserId ? party.TeacherUserId : party.ParentUserId;
        var now = clock.UtcNow;
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        switch (req.Action)
        {
            case "confirm":
                if (m.Status != "Requested" || m.AwaitingUserId != me) throw new BusinessRuleException("This meeting isn't waiting for you.");
                if (m.ScheduledAt < now) throw new BusinessRuleException("That time has passed. Propose a new time instead.");
                await CheckFreeAsync(m.TeacherId, m.ScheduledAt, m.DurationMinutes, m.Id, ct);
                m.Status = "Confirmed"; m.AwaitingUserId = null; m.Response = note;
                await NotifyAsync(m, other, "MEETING_CONFIRMED", "Meeting confirmed", "मुलाकात तय", ct);
                break;
            case "propose":
                if (m.Status != "Requested" || m.AwaitingUserId != me) throw new BusinessRuleException("This meeting isn't waiting for you.");
                if (req.NewTime is not { } t) throw new BusinessRuleException("Choose the new time.");
                var at = DateTime.SpecifyKind(t.ToUniversalTime(), DateTimeKind.Utc);
                if (at < now.AddHours(1) || at > now.AddDays(60)) throw new BusinessRuleException("Choose a time from an hour from now to 60 days ahead.");
                await CheckFreeAsync(m.TeacherId, at, m.DurationMinutes, m.Id, ct);
                m.ScheduledAt = at; m.AwaitingUserId = other; m.Response = note;
                await NotifyAsync(m, other, "MEETING_RESCHEDULED", "New time proposed", "नया समय प्रस्तावित", ct);
                break;
            case "decline":
                if (m.Status != "Requested" || m.AwaitingUserId != me) throw new BusinessRuleException("This meeting isn't waiting for you.");
                m.Status = "Declined"; m.AwaitingUserId = null; m.Response = note ?? "Declined";
                await NotifyAsync(m, other, "MEETING_DECLINED", "Meeting declined", "मुलाकात अस्वीकार", ct);
                break;
            case "cancel":
                if (m.Status is not ("Requested" or "Confirmed")) throw new BusinessRuleException("Only an open meeting can be cancelled.");
                if (m.ScheduledAt < now) throw new BusinessRuleException("The meeting time has passed.");
                if (string.IsNullOrWhiteSpace(note)) throw new BusinessRuleException("Say why it is cancelled.");
                m.Status = "Cancelled"; m.AwaitingUserId = null; m.Response = note;
                await NotifyAsync(m, other, "MEETING_CANCELLED", "Meeting cancelled", "मुलाकात रद्द", ct);
                break;
            default: throw new BusinessRuleException("Choose confirm, propose, decline or cancel.");
        }
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([m.Id], ct))[0];
    }

    public async Task<MeetingView> CompleteAsync(Guid id, CompleteMeetingRequest req, CancellationToken ct)
    {
        access.EnsureSend();
        var m = await db.ParentTeacherMeetings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Meeting");
        var party = await PartyAsync(m.ParentId, m.TeacherId, ct);
        if (access.UserId != party.TeacherUserId) throw new NotFoundException("Meeting");
        if (m.Status != "Confirmed") throw new BusinessRuleException("Only a confirmed meeting can be marked done.");
        if (m.ScheduledAt > clock.UtcNow) throw new BusinessRuleException("The meeting hasn't started yet.");
        if (string.IsNullOrWhiteSpace(req.Notes) || req.Notes.Length > 2000) throw new BusinessRuleException("Write the meeting notes (up to 2,000 characters).");
        m.Status = "Done"; m.Notes = req.Notes.Trim();
        await NotifyAsync(m, party.ParentUserId, "MEETING_NOTES", "Meeting notes", "मुलाकात का सारांश", ct);
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([m.Id], ct))[0];
    }

    /// <summary>The caller's meetings (as parent or teacher); the office with school-wide access sees all.</summary>
    public async Task<IReadOnlyList<MeetingView>> ListAsync(bool upcoming, bool all, CancellationToken ct)
    {
        access.EnsureRead();
        var me = access.UserId;
        var now = clock.UtcNow;
        var q = db.ParentTeacherMeetings.AsNoTracking().AsQueryable();
        if (!(all && await access.IsStaffAsync(ct) && await access.SchoolWideAsync(ct)))
        {
            var parent = await access.ParentIdAsync(ct);
            var teacher = await access.TeacherIdAsync(ct);
            q = q.Where(m => m.ParentId == parent || m.TeacherId == teacher);
        }
        q = upcoming ? q.Where(m => m.ScheduledAt >= now.AddHours(-2) && (m.Status == "Requested" || m.Status == "Confirmed")).OrderBy(m => m.ScheduledAt)
            : q.Where(m => m.ScheduledAt < now.AddHours(-2) || m.Status == "Done" || m.Status == "Declined" || m.Status == "Cancelled").OrderByDescending(m => m.ScheduledAt);
        var ids = await q.Select(m => m.Id).Take(200).ToListAsync(ct);
        return await ViewsAsync(ids, ct);
    }

    internal async Task<List<MeetingView>> ViewsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var me = access.UserId;
        var now = clock.UtcNow;
        var rows = await db.ParentTeacherMeetings.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var parentIds = rows.Select(r => r.ParentId).Distinct().ToList();
        var teacherIds = rows.Select(r => r.TeacherId).Distinct().ToList();
        var parents = await db.Parents.AsNoTracking().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => new { p.FullName, p.UserId }, ct);
        var teachers = await db.Teachers.AsNoTracking().Where(t => teacherIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => new { t.FullName, t.UserId }, ct);
        var studentIds = rows.Select(r => r.StudentId).Distinct().ToList();
        var students = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => StudentService.FullName(s), ct);
        var classes = await db.StudentEnrollments.AsNoTracking().Where(e => studentIds.Contains(e.StudentId) && e.IsCurrent)
            .Select(e => new { e.StudentId, L = e.Section.Class.Name + " " + e.Section.Name }).ToListAsync(ct);
        return ids.Select(id => rows.First(r => r.Id == id)).Select(m =>
        {
            var teacherUser = teachers.GetValueOrDefault(m.TeacherId)?.UserId;
            var parentUser = parents.GetValueOrDefault(m.ParentId)?.UserId;
            var participant = me == teacherUser || me == parentUser;
            return new MeetingView(m.Id, m.StudentId, students.GetValueOrDefault(m.StudentId) ?? "—", classes.FirstOrDefault(c => c.StudentId == m.StudentId)?.L,
                m.ParentId, parents.GetValueOrDefault(m.ParentId)?.FullName ?? "—", m.TeacherId, teachers.GetValueOrDefault(m.TeacherId)?.FullName ?? "—",
                m.ScheduledAt, m.DurationMinutes, m.Mode, m.Status, m.Agenda, m.Notes, m.Response, m.RequestedByUserId == parentUser ? "parent" : "teacher",
                m.AwaitingUserId == me && m.Status == "Requested", participant && m.Status is "Requested" or "Confirmed" && m.ScheduledAt > now,
                me == teacherUser && m.Status == "Confirmed" && m.ScheduledAt <= now);
        }).ToList();
    }

    private async Task<Party> PartyAsync(Guid parentId, Guid teacherId, CancellationToken ct)
    {
        var p = await db.Parents.Where(x => x.Id == parentId).Select(x => x.UserId).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("This parent has no app login yet.");
        var t = await db.Teachers.Where(x => x.Id == teacherId).Select(x => x.UserId).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("This teacher has no app login yet.");
        return new Party(parentId, p, teacherId, t);
    }

    private async Task CheckFreeAsync(Guid teacherId, DateTime at, int minutes, Guid? except, CancellationToken ct)
    {
        var end = at.AddMinutes(minutes);
        var windowStart = at.AddMinutes(-120);   // meetings last at most 120 minutes
        var nearby = await db.ParentTeacherMeetings.AsNoTracking().Where(m => m.TeacherId == teacherId && m.Id != except && (m.Status == "Confirmed" || m.Status == "Requested")
            && m.ScheduledAt < end && m.ScheduledAt > windowStart).Select(m => new { m.ScheduledAt, m.DurationMinutes }).ToListAsync(ct);
        var clash = nearby.Any(m => m.ScheduledAt.AddMinutes(m.DurationMinutes) > at);
        if (clash) throw new BusinessRuleException("The teacher already has a meeting at that time. Choose another time.");
    }

    private async Task NotifyAsync(ParentTeacherMeeting m, Guid to, string type, string titleEn, string titleHi, CancellationToken ct)
    {
        var student = await db.Students.Where(s => s.Id == m.StudentId).Select(s => s.FirstName).FirstOrDefaultAsync(ct) ?? "";
        var tz = TimeZoneInfo.FindSystemTimeZoneById(await db.Schools.Select(s => s.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata");
        var local = TimeZoneInfo.ConvertTimeFromUtc(m.ScheduledAt, tz);
        await notices.AddAsync([to], new Notice(type, titleEn, $"About {student} · {local:ddd d MMM, h:mm tt}", titleHi, $"{student} के बारे में · {local:dd/MM HH:mm}",
            new { meetingId = m.Id, at = clock.UtcNow.Ticks }), ct);
    }
}

/// <summary>What the school has sent a parent and discussed with them (for the office).</summary>
public sealed class CommunicationHistoryService(IAppDbContext db, CommunicationAccess access, MessagingService messaging, MeetingService meetings)
{
    public async Task<CommunicationHistory> ForParentAsync(Guid parentId, CancellationToken ct)
    {
        access.EnsureRead();
        if (!await access.IsStaffAsync(ct) || !await access.SchoolWideAsync(ct)) throw new ForbiddenException();
        var p = await db.Parents.AsNoTracking().Where(x => x.Id == parentId).Select(x => new { x.FullName, x.Mobile, x.Email, x.UserId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Parent");
        var notices = new List<HistoryNotice>();
        List<ThreadListItem> threads = [];
        int received = 0, read = 0;
        if (p.UserId is { } uid)
        {
            var rows = await db.Notifications.AsNoTracking().Where(n => n.UserId == uid).OrderByDescending(n => n.CreatedAt).Take(100)
                .Select(n => new { n.Id, n.CreatedAt, n.Type, n.Title, n.Body, n.ReadAt }).ToListAsync(ct);
            var ids = rows.Select(r => r.Id).ToList();
            var logs = await db.NotificationLogs.AsNoTracking().Where(l => ids.Contains(l.NotificationId)).Select(l => new { l.NotificationId, l.Channel, l.Status }).ToListAsync(ct);
            notices = rows.Select(r => new HistoryNotice(r.CreatedAt, r.Type, r.Title, r.Body, r.ReadAt,
                logs.Where(l => l.NotificationId == r.Id).GroupBy(l => new { l.Channel, l.Status }).Select(g => new ChannelCount(g.Key.Channel, g.Key.Status, g.Count())).ToList())).ToList();
            var t = await db.MessageThreads.AsNoTracking().Where(x => x.ParentUserId == uid).OrderByDescending(x => x.LastMessageAt).Take(50).ToListAsync(ct);
            threads = await messaging.ItemsAsync(t, uid, ct);
            received = await db.AnnouncementRecipients.CountAsync(r => r.UserId == uid, ct);
            read = await db.AnnouncementRecipients.CountAsync(r => r.UserId == uid && r.ReadAt != null, ct);
        }
        var meetingIds = await db.ParentTeacherMeetings.AsNoTracking().Where(m => m.ParentId == parentId).OrderByDescending(m => m.ScheduledAt).Select(m => m.Id).Take(50).ToListAsync(ct);
        return new CommunicationHistory(parentId, p.FullName, p.Mobile, p.Email, p.UserId is not null, notices, threads, await meetings.ViewsAsync(meetingIds, ct), received, read);
    }
}

/// <summary>The delivery log for the office: every SMS, email, WhatsApp message and push, with retries.</summary>
public sealed class DeliveryReportService(IAppDbContext db, CommunicationAccess access, ChannelConfigService channels, NotificationSettingsService settings, IClock clock)
{
    private void Ensure() { if (!access.CanSeeDeliveries) throw new ForbiddenException(); }

    public async Task<PagedResult<DeliveryRow>> ListAsync(DeliveryQuery q, CancellationToken ct)
    {
        Ensure();
        var tz = await TzAsync(ct);
        var rows = db.NotificationLogs.AsNoTracking().AsQueryable();
        if (q.Channel is { } c) rows = rows.Where(l => l.Channel == c);
        if (q.Status is { } s) rows = rows.Where(l => l.Status == s);
        if (q.From is { } f) { var fu = TimeZoneInfo.ConvertTimeToUtc(f.ToDateTime(TimeOnly.MinValue), tz); rows = rows.Where(l => l.CreatedAt >= fu); }
        if (q.To is { } t) { var tu = TimeZoneInfo.ConvertTimeToUtc(t.AddDays(1).ToDateTime(TimeOnly.MinValue), tz); rows = rows.Where(l => l.CreatedAt < tu); }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            rows = rows.Where(l => l.Destination.ToLower().Contains(term) || l.Notification.Title.ToLower().Contains(term)
                || db.Users.Any(u => u.Id == l.Notification.UserId && u.FullName.ToLower().Contains(term)));
        }
        var size = Math.Clamp(q.PageSize, 1, 200);
        var total = await rows.CountAsync(ct);
        var page = await rows.OrderByDescending(l => l.CreatedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size)
            .Select(l => new { l.Id, l.CreatedAt, l.Notification.UserId, l.Notification.Type, l.Notification.Title, l.Channel, l.Destination, l.Status, l.Attempts, l.NextAttemptAt,
                l.SentAt, l.DeliveredAt, l.Error, l.ProviderMessageId }).ToListAsync(ct);
        var users = page.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new PagedResult<DeliveryRow>(page.Select(r => new DeliveryRow(r.Id, r.CreatedAt, names.GetValueOrDefault(r.UserId) ?? "—", r.Type, r.Title, r.Channel,
            r.Channel == NotificationChannel.Push ? "App" : r.Destination, r.Status, r.Attempts, r.NextAttemptAt, r.SentAt, r.DeliveredAt, r.Error,
            r.Channel == NotificationChannel.Push ? null : r.ProviderMessageId)).ToList(), Math.Max(q.Page, 1), size, total);
    }

    public async Task<DeliverySummary> SummaryAsync(CancellationToken ct)
    {
        Ensure();
        var tz = await TzAsync(ct);
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        var start = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), tz);
        var month = TimeZoneInfo.ConvertTimeToUtc(new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue), tz);
        var counts = await db.NotificationLogs.AsNoTracking().Where(l => l.CreatedAt >= start).GroupBy(l => new { l.Channel, l.Status })
            .Select(g => new ChannelCount(g.Key.Channel, g.Key.Status, g.Count())).ToListAsync(ct);
        var smsToday = await db.NotificationLogs.CountAsync(l => l.Channel == NotificationChannel.Sms && l.SentAt >= start, ct);
        var smsMonth = await db.NotificationLogs.CountAsync(l => l.Channel == NotificationChannel.Sms && l.SentAt >= month, ct);
        var queued = await db.NotificationLogs.CountAsync(l => l.Status == DeliveryStatus.Queued, ct);
        var failed = counts.Where(c => c.Status == DeliveryStatus.Failed).Sum(c => c.Count);
        return new DeliverySummary(today, counts, smsToday, (await settings.GetAsync(ct)).SmsDailyLimit, smsMonth, queued, failed, await channels.ListAsync(ct), channels.PushConfigured);
    }

    /// <summary>Puts failed deliveries from the last 7 days (or the given ones) back in the queue.</summary>
    public async Task<int> RetryAsync(IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        Ensure();
        var since = clock.UtcNow.AddDays(-7);
        var q = db.NotificationLogs.Where(l => l.Status == DeliveryStatus.Failed && l.CreatedAt >= since);
        if (ids is { Count: > 0 }) q = q.Where(l => ids.Contains(l.Id));
        return await q.ExecuteUpdateAsync(u => u.SetProperty(l => l.Status, DeliveryStatus.Queued).SetProperty(l => l.Attempts, 0)
            .SetProperty(l => l.NextAttemptAt, (DateTime?)null).SetProperty(l => l.Error, (string?)null), ct);
    }

    private async Task<TimeZoneInfo> TzAsync(CancellationToken ct) =>
        TimeZoneInfo.FindSystemTimeZoneById(await db.Schools.Select(s => s.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata");
}
