using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>
/// Notices and circulars. Office staff (announcements.manage) can address anyone and add SMS, email or WhatsApp;
/// teachers (communication.send) can address the parents and students of sections they teach, in the app only.
/// Publishing resolves the audience once into recipient rows, so read and acknowledgement figures stay exact.
/// </summary>
public sealed class AnnouncementService(IAppDbContext db, CommunicationAccess access, NotificationQueue notices, ChannelConfigService channels,
    FileService files, ISpreadsheet sheets, IClock clock)
{
    public const string OwnerType = "Announcement";
    private sealed record Recip(Guid UserId, string Role, Guid? StudentId, Guid? SectionId);

    // ---------------- audience ----------------

    public async Task<AudienceOptions> AudienceOptionsAsync(CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var mySections = await MySectionsAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == session!.Id && (mySections == null || mySections.Contains(s.Id)))
            .OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name).Select(s => new AudienceOption(s.Id, s.Class.Name + " " + s.Name, s.Class.Name)).ToListAsync(ct);
        var classes = mySections is not null ? [] : await db.Classes.AsNoTracking().OrderBy(c => c.DisplayOrder).Select(c => new AudienceOption(c.Id, c.Name, null)).ToListAsync(ct);
        var roles = mySections is not null ? [] : await db.Roles.AsNoTracking().Where(r => r.SystemRole != SystemRole.SuperAdmin).OrderBy(r => r.Name).Select(r => new AudienceOption(r.Id, r.Name, null)).ToListAsync(ct);
        var enabled = new List<string>();
        if (mySections is null)
            foreach (var (c, name) in new[] { (NotificationChannel.Sms, "sms"), (NotificationChannel.Email, "email"), (NotificationChannel.WhatsApp, "whatsapp") })
                if (await channels.EnabledAsync(c, ct) is not null) enabled.Add(name);
        return new AudienceOptions(classes, sections, roles, mySections is null, enabled);
    }

    /// <summary>Null = may address anyone (announcements.manage); otherwise the sections this teacher teaches or is class teacher of.</summary>
    private async Task<HashSet<Guid>?> MySectionsAsync(CancellationToken ct)
    {
        if (access.CanManageAnnouncements) return null;
        var teacher = await access.TeacherIdAsync(ct);
        if (teacher is null) return [];
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var taught = await db.TeacherAssignments.Where(a => a.TeacherId == teacher && a.AcademicSessionId == session).Select(a => a.SectionId).ToListAsync(ct);
        var classTeacher = await db.Sections.Where(s => s.ClassTeacherId == teacher && s.AcademicSessionId == session).Select(s => s.Id).ToListAsync(ct);
        return taught.Concat(classTeacher).ToHashSet();
    }

    private async Task EnsureAuthorAsync(CancellationToken ct)
    {
        if (access.CanManageAnnouncements) return;
        if (!access.CanSend || await access.TeacherIdAsync(ct) is null) throw new ForbiddenException();
    }

    private async Task<List<Recip>> ResolveAsync(AudienceType audience, IReadOnlyList<Guid> ids, IReadOnlyCollection<string> groups, CancellationToken ct)
    {
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var list = new List<Recip>();
        async Task FromSectionsAsync(IReadOnlyCollection<Guid>? sectionIds)
        {
            var enrol = db.StudentEnrollments.AsNoTracking().Where(e => e.IsCurrent && e.AcademicSessionId == session!.Id && e.Student.Status == StudentStatus.Active);
            if (sectionIds is not null) enrol = enrol.Where(e => sectionIds.Contains(e.SectionId));
            if (groups.Contains("students"))
                list.AddRange((await enrol.Where(e => e.Student.UserId != null).Select(e => new { e.Student.UserId, e.StudentId, e.SectionId }).ToListAsync(ct))
                    .Select(e => new Recip(e.UserId!.Value, "student", e.StudentId, e.SectionId)));
            if (groups.Contains("parents"))
                list.AddRange((await db.ParentStudentMappings.AsNoTracking().Where(m => m.Parent.UserId != null && enrol.Any(e => e.StudentId == m.StudentId))
                        .Select(m => new { m.Parent.UserId, m.StudentId, SectionId = enrol.Where(e => e.StudentId == m.StudentId).Select(e => e.SectionId).First() }).ToListAsync(ct))
                    .Select(m => new Recip(m.UserId!.Value, "parent", m.StudentId, m.SectionId)));
            if (groups.Contains("staff"))
            {
                if (sectionIds is null)
                {
                    var staff = await db.UserRoles.AsNoTracking().Where(r => r.User.IsActive && (r.Role.SystemRole == null || (r.Role.SystemRole != SystemRole.Parent && r.Role.SystemRole != SystemRole.Student && r.Role.SystemRole != SystemRole.SuperAdmin)))
                        .Select(r => r.UserId).Distinct().ToListAsync(ct);
                    list.AddRange(staff.Select(u => new Recip(u, "staff", null, null)));
                }
                else
                {
                    var teachers = await db.TeacherAssignments.AsNoTracking().Where(a => sectionIds.Contains(a.SectionId) && a.AcademicSessionId == session!.Id && a.Teacher.UserId != null)
                        .Select(a => new { a.Teacher.UserId, a.SectionId })
                        .Union(db.Sections.Where(s => sectionIds.Contains(s.Id) && s.ClassTeacherId != null)
                            .Join(db.Teachers.Where(t => t.UserId != null), s => s.ClassTeacherId, t => t.Id, (s, t) => new { t.UserId, SectionId = s.Id }))
                        .ToListAsync(ct);
                    list.AddRange(teachers.Select(t => new Recip(t.UserId!.Value, "staff", null, t.SectionId)));
                }
            }
        }
        switch (audience)
        {
            case AudienceType.School: await FromSectionsAsync(null); break;
            case AudienceType.Class:
                await FromSectionsAsync(await db.Sections.Where(s => ids.Contains(s.ClassId) && s.AcademicSessionId == session!.Id).Select(s => s.Id).ToListAsync(ct)); break;
            case AudienceType.Section: await FromSectionsAsync(ids); break;
            case AudienceType.Role:
                var holders = await db.UserRoles.AsNoTracking().Where(r => ids.Contains(r.RoleId) && r.User.IsActive).Select(r => new { r.UserId, r.Role.SystemRole }).ToListAsync(ct);
                list.AddRange(holders.Select(h => new Recip(h.UserId, h.SystemRole == SystemRole.Parent ? "parent" : h.SystemRole == SystemRole.Student ? "student" : "staff", null, null)));
                break;
            case AudienceType.Individual:
                var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct);
                list.AddRange(users.Select(u => new Recip(u, "staff", null, null)));
                break;
        }
        return list.GroupBy(r => r.UserId).Select(g => g.First()).ToList();
    }

    // ---------------- drafts ----------------

    public async Task<AnnouncementDetail> CreateAsync(SaveAnnouncementRequest req, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        await CheckAudienceAsync(req, ct);
        var a = new Announcement { PublishedBy = access.UserId, PublishAt = clock.UtcNow, Status = AnnouncementStatus.Draft };
        Apply(a, req);
        db.Announcements.Add(a);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a.Id, ct);
    }

    public async Task<AnnouncementDetail> UpdateAsync(Guid id, SaveAnnouncementRequest req, CancellationToken ct)
    {
        var a = await EditableAsync(id, ct);
        await CheckAudienceAsync(req, ct);
        Apply(a, req);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var a = await EditableAsync(id, ct);
        db.Announcements.Remove(a);
        await db.SaveChangesAsync(ct);
    }

    private async Task CheckAudienceAsync(SaveAnnouncementRequest req, CancellationToken ct)
    {
        var mine = await MySectionsAsync(ct);
        if (mine is null) return;
        if (req.Audience != AudienceType.Section || req.AudienceIds is null || req.AudienceIds.Any(i => !mine.Contains(i)))
            throw new BusinessRuleException("Teachers can send notices to the sections they teach.");
        if (req.Groups.Contains("staff")) throw new BusinessRuleException("Teachers can send notices to parents and students.");
        if (req.ExtraChannels is { Count: > 0 }) throw new BusinessRuleException("SMS, email and WhatsApp notices are sent by the school office.");
    }

    private static void Apply(Announcement a, SaveAnnouncementRequest r)
    {
        a.Title = r.Title.Trim();
        a.Body = r.Body.Trim();
        a.Audience = r.Audience;
        a.AudienceIdsJson = r.Audience == AudienceType.School ? null : JsonSerializer.Serialize(r.AudienceIds?.Distinct().ToList() ?? []);
        a.AudienceGroups = string.Join(',', r.Groups.Distinct().OrderBy(x => x));
        a.IsCircular = r.IsCircular;
        a.RequiresAcknowledgement = r.RequiresAcknowledgement;
        a.IsUrgent = r.IsUrgent;
        a.ExtraChannels = r.ExtraChannels is { Count: > 0 } ? string.Join(',', r.ExtraChannels.Distinct()) : null;
        a.ExpiresAt = r.ExpiresAt is { } e ? DateTime.SpecifyKind(e.ToUniversalTime(), DateTimeKind.Utc) : null;
    }

    private async Task<Announcement> EditableAsync(Guid id, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        var a = await db.Announcements.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Announcement");
        if (!access.CanManageAnnouncements && a.PublishedBy != access.UserId) throw new NotFoundException("Announcement");
        if (a.Status is not (AnnouncementStatus.Draft or AnnouncementStatus.Scheduled)) throw new BusinessRuleException("A published notice can't be changed. Withdraw it and send a corrected one.");
        return a;
    }

    // ---------------- attachments ----------------

    public async Task<AnnouncementDetail> AttachAsync(Guid id, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var a = await EditableAsync(id, ct);
        if (await db.FileAttachments.CountAsync(f => f.OwnerEntityType == OwnerType && f.OwnerEntityId == a.Id, ct) >= 3) throw new BusinessRuleException("Attach at most three files.");
        await files.UploadDocumentAsync(content, fileName, contentType, length, OwnerType, a.Id, ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    public async Task<AnnouncementDetail> DetachAsync(Guid id, Guid fileId, CancellationToken ct)
    {
        var a = await EditableAsync(id, ct);
        var f = await db.FileAttachments.FirstOrDefaultAsync(x => x.Id == fileId && x.OwnerEntityType == OwnerType && x.OwnerEntityId == a.Id, ct) ?? throw new NotFoundException("File");
        db.FileAttachments.Remove(f);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    // ---------------- publish ----------------

    /// <summary>Publishes now (PublishAt null or past) or schedules for later.</summary>
    public async Task<AnnouncementDetail> PublishAsync(Guid id, ScheduleRequest req, CancellationToken ct)
    {
        var a = await EditableAsync(id, ct);
        var now = clock.UtcNow;
        if (req.PublishAt is { } at && at.ToUniversalTime() > now.AddMinutes(1))
        {
            if (at.ToUniversalTime() > now.AddDays(60)) throw new BusinessRuleException("Schedule at most 60 days ahead.");
            a.PublishAt = DateTime.SpecifyKind(at.ToUniversalTime(), DateTimeKind.Utc);
            a.Status = AnnouncementStatus.Scheduled;
            await db.SaveChangesAsync(ct);
            return await DetailAsync(id, ct);
        }
        await PublishCoreAsync(a, ct);
        return await DetailAsync(id, ct);
    }

    private async Task PublishCoreAsync(Announcement a, CancellationToken ct)
    {
        var ids = string.IsNullOrEmpty(a.AudienceIdsJson) ? [] : JsonSerializer.Deserialize<List<Guid>>(a.AudienceIdsJson) ?? [];
        var recipients = await ResolveAsync(a.Audience, ids, a.AudienceGroups.Split(',', StringSplitOptions.RemoveEmptyEntries), ct);
        if (recipients.Count == 0) throw new BusinessRuleException("Nobody with an app login is in this audience yet.");
        var now = clock.UtcNow;
        a.Status = AnnouncementStatus.Published; a.PublishedAt = now; a.PublishAt = now; a.RecipientCount = recipients.Count;
        foreach (var r in recipients)
            db.AnnouncementRecipients.Add(new AnnouncementRecipient { AnnouncementId = a.Id, UserId = r.UserId, Role = r.Role, StudentId = r.StudentId, SectionId = r.SectionId });
        var preview = Preview(a.Body, 160);
        var extra = (a.ExtraChannels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c switch { "sms" => NotificationChannel.Sms, "email" => NotificationChannel.Email, _ => NotificationChannel.WhatsApp }).ToList();
        var title = a.IsCircular ? $"Circular: {a.Title}" : a.Title;
        var titleHi = a.IsCircular ? $"परिपत्र: {a.Title}" : a.Title;
        await notices.AddAsync(recipients.Select(r => r.UserId), new Notice("ANNOUNCEMENT", title, preview, titleHi, preview, new { announcementId = a.Id }),
            new NoticeOptions(extra, a.IsUrgent, true), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Publishes scheduled notices that are due (called by the dispatcher job).</summary>
    public async Task<int> PublishDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var due = await db.Announcements.Where(a => a.Status == AnnouncementStatus.Scheduled && a.PublishAt <= now).OrderBy(a => a.PublishAt).Take(20).ToListAsync(ct);
        var n = 0;
        foreach (var a in due)
        {
            try { await PublishCoreAsync(a, ct); n++; }
            catch (BusinessRuleException e) { a.Status = AnnouncementStatus.Draft; a.WithdrawReason = $"Not sent: {e.Message}"; await db.SaveChangesAsync(ct); }
        }
        return n;
    }

    public async Task<AnnouncementDetail> WithdrawAsync(Guid id, WithdrawRequest req, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new BusinessRuleException("Say why it is being withdrawn.");
        var a = await db.Announcements.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Announcement");
        if (!access.CanManageAnnouncements && a.PublishedBy != access.UserId) throw new NotFoundException("Announcement");
        if (a.Status != AnnouncementStatus.Published) throw new BusinessRuleException("Only a published notice can be withdrawn.");
        a.Status = AnnouncementStatus.Withdrawn; a.WithdrawnAt = clock.UtcNow; a.WithdrawReason = req.Reason.Trim();
        // Deliveries not yet sent are cancelled.
        var notificationIds = db.Notifications.Where(n => n.Type == "ANNOUNCEMENT" && n.DataJson == JsonSerializer.Serialize(new { announcementId = a.Id }, (JsonSerializerOptions?)null)).Select(n => n.Id);
        await db.NotificationLogs.Where(l => notificationIds.Contains(l.NotificationId) && l.Status == DeliveryStatus.Queued)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.Status, DeliveryStatus.Skipped).SetProperty(l => l.Error, "The notice was withdrawn."), ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    /// <summary>Reminds recipients who haven't read it (or acknowledged it, when required). At most once every 12 hours.</summary>
    public async Task<int> RemindAsync(Guid id, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        var a = await db.Announcements.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Announcement");
        if (!access.CanManageAnnouncements && a.PublishedBy != access.UserId) throw new NotFoundException("Announcement");
        if (a.Status != AnnouncementStatus.Published) throw new BusinessRuleException("Only a published notice can be reminded about.");
        var now = clock.UtcNow;
        var pending = await db.AnnouncementRecipients.Where(r => r.AnnouncementId == id && (a.RequiresAcknowledgement ? r.AcknowledgedAt == null : r.ReadAt == null)
            && (r.RemindedAt == null || r.RemindedAt < now.AddHours(-12))).ToListAsync(ct);
        if (pending.Count == 0) throw new BusinessRuleException("Everyone has already seen it, or was reminded in the last 12 hours.");
        foreach (var r in pending) r.RemindedAt = now;
        var what = a.RequiresAcknowledgement ? "Please read and acknowledge" : "Please read";
        var whatHi = a.RequiresAcknowledgement ? "कृपया पढ़कर स्वीकार करें" : "कृपया पढ़ें";
        await notices.AddAsync(pending.Select(r => r.UserId), new Notice("ANNOUNCEMENT_REMINDER", $"Reminder: {a.Title}", what, $"अनुस्मारक: {a.Title}", whatHi,
            new { announcementId = a.Id, at = now.Ticks }), new NoticeOptions(null, false, true), ct);
        await db.SaveChangesAsync(ct);
        return pending.Count;
    }

    // ---------------- reading ----------------

    public async Task<PagedResult<AnnouncementListItem>> ListAsync(AnnouncementStatus? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var uid = access.UserId;
        var q = db.Announcements.AsNoTracking().AsQueryable();
        if (!access.CanManageAnnouncements) q = q.Where(a => a.PublishedBy == uid);
        if (status is { } st) q = q.Where(a => a.Status == st);
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToLower(); q = q.Where(a => a.Title.ToLower().Contains(term)); }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(a => a.Status == AnnouncementStatus.Draft || a.Status == AnnouncementStatus.Scheduled).ThenByDescending(a => a.PublishAt)
            .Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize)
            .Select(a => new
            {
                a, Read = db.AnnouncementRecipients.Count(r => r.AnnouncementId == a.Id && r.ReadAt != null),
                Ack = db.AnnouncementRecipients.Count(r => r.AnnouncementId == a.Id && r.AcknowledgedAt != null),
                Files = db.FileAttachments.Count(f => f.OwnerEntityType == OwnerType && f.OwnerEntityId == a.Id)
            }).ToListAsync(ct);
        var authors = await Names(rows.Select(r => r.a.PublishedBy), ct);
        var labels = await LabelsAsync(rows.Select(r => r.a).ToList(), ct);
        return new PagedResult<AnnouncementListItem>(rows.Select(r => new AnnouncementListItem(r.a.Id, r.a.Title, Preview(r.a.Body, 120), r.a.Status, r.a.Audience, labels[r.a.Id],
            r.a.IsCircular, r.a.RequiresAcknowledgement, r.a.IsUrgent, r.a.PublishAt, r.a.PublishedAt, r.a.ExpiresAt, authors.GetValueOrDefault(r.a.PublishedBy) ?? "—",
            r.a.RecipientCount, r.Read, r.Ack, r.Files, r.a.Status is AnnouncementStatus.Draft or AnnouncementStatus.Scheduled)).ToList(), Math.Max(page, 1), pageSize, total);
    }

    public async Task<AnnouncementDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        await EnsureAuthorAsync(ct);
        var a = await db.Announcements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Announcement");
        if (!access.CanManageAnnouncements && a.PublishedBy != access.UserId) throw new NotFoundException("Announcement");
        var read = await db.AnnouncementRecipients.CountAsync(r => r.AnnouncementId == id && r.ReadAt != null, ct);
        var ack = await db.AnnouncementRecipients.CountAsync(r => r.AnnouncementId == id && r.AcknowledgedAt != null, ct);
        var ids = string.IsNullOrEmpty(a.AudienceIdsJson) ? [] : JsonSerializer.Deserialize<List<Guid>>(a.AudienceIdsJson) ?? [];
        var groups = a.AudienceGroups.Split(',', StringSplitOptions.RemoveEmptyEntries);
        int? estimate = a.Status is AnnouncementStatus.Draft or AnnouncementStatus.Scheduled ? (await ResolveAsync(a.Audience, ids, groups, ct)).Count : null;
        return new AnnouncementDetail(a.Id, a.Title, a.Body, a.Status, a.Audience, ids, groups, (await LabelsAsync([a], ct))[a.Id], a.IsCircular, a.RequiresAcknowledgement, a.IsUrgent,
            (a.ExtraChannels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), a.PublishAt, a.PublishedAt, a.ExpiresAt,
            (await Names([a.PublishedBy], ct)).GetValueOrDefault(a.PublishedBy) ?? "—", a.PublishedBy, a.RecipientCount, read, ack, await AttachmentsAsync(a.Id, ct),
            a.Status is AnnouncementStatus.Draft or AnnouncementStatus.Scheduled, a.WithdrawReason, estimate);
    }

    public async Task<AnnouncementStats> StatsAsync(Guid id, CancellationToken ct)
    {
        var d = await DetailAsync(id, ct);
        var rows = await db.AnnouncementRecipients.AsNoTracking().Where(r => r.AnnouncementId == id)
            .Select(r => new { r.UserId, r.Role, r.StudentId, r.SectionId, r.ReadAt, r.AcknowledgedAt }).ToListAsync(ct);
        var names = await Names(rows.Select(r => r.UserId), ct);
        var studentIds = rows.Where(r => r.StudentId != null).Select(r => r.StudentId!.Value).Distinct().ToList();
        var students = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => StudentService.FullName(s), ct);
        var sectionIds = rows.Where(r => r.SectionId != null).Select(r => r.SectionId!.Value).Distinct().ToList();
        var sections = await db.Sections.AsNoTracking().Where(s => sectionIds.Contains(s.Id)).Select(s => new { s.Id, Label = s.Class.Name + " " + s.Name, s.Class.DisplayOrder, s.Name })
            .ToListAsync(ct);
        var bySection = rows.GroupBy(r => r.SectionId).Select(g =>
        {
            var sec = sections.FirstOrDefault(s => s.Id == g.Key);
            return (Order: sec?.DisplayOrder ?? 999, Name: sec?.Name ?? "", Stat: new SectionStat(g.Key, sec?.Label ?? "Staff and others", g.Count(), g.Count(r => r.ReadAt != null), g.Count(r => r.AcknowledgedAt != null)));
        }).OrderBy(x => x.Order).ThenBy(x => x.Name).Select(x => x.Stat).ToList();
        var data = JsonSerializer.Serialize(new { announcementId = id });
        var deliveries = await db.NotificationLogs.AsNoTracking().Where(l => l.Notification.Type == "ANNOUNCEMENT" && l.Notification.DataJson == data)
            .GroupBy(l => new { l.Channel, l.Status }).Select(g => new ChannelCount(g.Key.Channel, g.Key.Status, g.Count())).ToListAsync(ct);
        return new AnnouncementStats(id, d.Recipients, d.Read, d.Acknowledged, bySection,
            rows.Select(r => new RecipientRow(r.UserId, names.GetValueOrDefault(r.UserId) ?? "—", r.Role, r.StudentId is { } s ? students.GetValueOrDefault(s) : null,
                r.SectionId is { } sec ? sections.FirstOrDefault(x => x.Id == sec)?.Label : null, r.ReadAt, r.AcknowledgedAt))
                .OrderBy(r => r.ReadAt != null).ThenBy(r => r.Section).ThenBy(r => r.Name).ToList(), deliveries);
    }

    public async Task<(byte[] Content, string FileName)> StatsExcelAsync(Guid id, CancellationToken ct)
    {
        var s = await StatsAsync(id, ct);
        var d = await DetailAsync(id, ct);
        var rows = s.Rows.Select(r => (IReadOnlyList<object?>)[r.Name, r.Role, r.Student, r.Section, r.ReadAt?.ToString("yyyy-MM-dd HH:mm"), r.AcknowledgedAt?.ToString("yyyy-MM-dd HH:mm")]).ToList();
        return (sheets.Write([new Sheet("Recipients", ["Name", "Role", "Student", "Section", "Read (UTC)", "Acknowledged (UTC)"], rows,
            [$"{d.Title} · {s.Recipients} recipients, {s.Read} read, {s.Acknowledged} acknowledged"])]), $"notice-{id.ToString()[..8]}-recipients.xlsx");
    }

    /// <summary>Notices addressed to the signed-in user (published, not withdrawn or expired), newest first.</summary>
    public async Task<PagedResult<MyNotice>> MineAsync(int page, int pageSize, CancellationToken ct)
    {
        access.EnsureRead();
        var uid = access.UserId;
        var now = clock.UtcNow;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.AnnouncementRecipients.AsNoTracking().Where(r => r.UserId == uid && r.Announcement.Status == AnnouncementStatus.Published && !r.Announcement.IsDeleted
            && (r.Announcement.ExpiresAt == null || r.Announcement.ExpiresAt > now));
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(r => r.Announcement.PublishedAt).Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize)
            .Select(r => new { r.Announcement, r.ReadAt, r.AcknowledgedAt, r.StudentId, r.Role }).ToListAsync(ct);
        var authors = await Names(rows.Select(r => r.Announcement.PublishedBy), ct);
        var studentIds = rows.Where(r => r.StudentId != null && r.Role == "parent").Select(r => r.StudentId!.Value).Distinct().ToList();
        var students = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FirstName, ct);
        var list = new List<MyNotice>();
        foreach (var r in rows)
            list.Add(new MyNotice(r.Announcement.Id, r.Announcement.Title, r.Announcement.Body, r.Announcement.IsCircular, r.Announcement.IsUrgent, r.Announcement.RequiresAcknowledgement,
                r.Announcement.PublishedAt ?? r.Announcement.PublishAt, authors.GetValueOrDefault(r.Announcement.PublishedBy) ?? "School", r.ReadAt, r.AcknowledgedAt,
                await AttachmentsAsync(r.Announcement.Id, ct), r.Role == "parent" && r.StudentId is { } sid ? students.GetValueOrDefault(sid) : null));
        return new PagedResult<MyNotice>(list, Math.Max(page, 1), pageSize, total);
    }

    /// <summary>Marks a notice read (and its inbox notification); with acknowledge, also records the acknowledgement.</summary>
    public async Task<MyNotice> OpenAsync(Guid id, bool acknowledge, CancellationToken ct)
    {
        access.EnsureRead();
        var uid = access.UserId;
        var now = clock.UtcNow;
        var r = await db.AnnouncementRecipients.Include(x => x.Announcement).FirstOrDefaultAsync(x => x.AnnouncementId == id && x.UserId == uid
            && x.Announcement.Status == AnnouncementStatus.Published, ct) ?? throw new NotFoundException("Notice");
        r.ReadAt ??= now;
        if (acknowledge)
        {
            if (!r.Announcement.RequiresAcknowledgement) throw new BusinessRuleException("This notice doesn't need an acknowledgement.");
            r.AcknowledgedAt ??= now;
        }
        var data = JsonSerializer.Serialize(new { announcementId = id });
        await db.Notifications.Where(n => n.UserId == uid && n.Type == "ANNOUNCEMENT" && n.DataJson == data && n.ReadAt == null).ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
        await db.SaveChangesAsync(ct);
        var mine = await MineAsync(1, 100, ct);
        return mine.Items.FirstOrDefault(n => n.Id == id) ?? throw new NotFoundException("Notice");
    }

    /// <summary>Whether the user may open an announcement's attachment: a recipient, its author, or the office.</summary>
    public static async Task<bool> CanOpenAttachmentAsync(IAppDbContext db, Guid announcementId, Guid userId, bool manage, CancellationToken ct) =>
        manage || await db.Announcements.AnyAsync(a => a.Id == announcementId && a.PublishedBy == userId, ct)
               || await db.AnnouncementRecipients.AnyAsync(r => r.AnnouncementId == announcementId && r.UserId == userId && r.Announcement.Status == AnnouncementStatus.Published, ct);

    // ---------------- helpers ----------------

    public static string Preview(string body, int max)
    {
        var flat = string.Join(' ', body.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }

    private async Task<IReadOnlyList<AttachmentView>> AttachmentsAsync(Guid id, CancellationToken ct) =>
        await db.FileAttachments.AsNoTracking().Where(f => f.OwnerEntityType == OwnerType && f.OwnerEntityId == id).OrderBy(f => f.CreatedAt)
            .Select(f => new AttachmentView(f.Id, f.FileName, f.ContentType, f.SizeBytes)).ToListAsync(ct);

    private async Task<Dictionary<Guid, string>> Names(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private async Task<Dictionary<Guid, string>> LabelsAsync(IReadOnlyList<Announcement> items, CancellationToken ct)
    {
        var allIds = items.SelectMany(a => string.IsNullOrEmpty(a.AudienceIdsJson) ? [] : JsonSerializer.Deserialize<List<Guid>>(a.AudienceIdsJson) ?? []).Distinct().ToList();
        var classes = await db.Classes.AsNoTracking().Where(c => allIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var sections = await db.Sections.AsNoTracking().Where(s => allIds.Contains(s.Id)).Select(s => new { s.Id, L = s.Class.Name + " " + s.Name }).ToDictionaryAsync(s => s.Id, s => s.L, ct);
        var roles = await db.Roles.AsNoTracking().Where(r => allIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        return items.ToDictionary(a => a.Id, a =>
        {
            var ids = string.IsNullOrEmpty(a.AudienceIdsJson) ? [] : JsonSerializer.Deserialize<List<Guid>>(a.AudienceIdsJson) ?? [];
            var groups = string.Join(", ", a.AudienceGroups.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(g => g switch { "parents" => "parents", "students" => "students", _ => "staff" }));
            string Few(IEnumerable<string> names) { var l = names.ToList(); return l.Count <= 3 ? string.Join(", ", l) : $"{string.Join(", ", l.Take(3))} +{l.Count - 3}"; }
            return a.Audience switch
            {
                AudienceType.School => $"Whole school ({groups})",
                AudienceType.Class => $"{Few(ids.Select(i => classes.GetValueOrDefault(i) ?? "?"))} ({groups})",
                AudienceType.Section => $"{Few(ids.Select(i => sections.GetValueOrDefault(i) ?? "?"))} ({groups})",
                AudienceType.Role => Few(ids.Select(i => roles.GetValueOrDefault(i) ?? "?")),
                _ => $"{ids.Count} people",
            };
        });
    }
}
