using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Timetabling;

/// <summary>
/// Arranging cover. For a date it lists teachers who are away (approved leave, or marked absent or on leave in staff
/// attendance) with the periods they would have taught, suggests free teachers for each period, and records the cover.
/// A substitute is notified and may mark that period's attendance.
/// </summary>
public sealed class SubstitutionService(IAppDbContext db, TimetableAccess access, TimetableSettingsService settings, TimetableLookup lookup,
    AttendanceCalendar calendar, NotificationQueue notices)
{
    private sealed record Slot(Guid PeriodId, Guid TimetableId, Guid SectionId, int Period, Guid? SubjectId, Guid? TeacherId);

    /// <summary>Every timetable period that runs on a date (version in force, working day, within the day's bell schedule).</summary>
    private async Task<(string Kind, string? Holiday, DayPlan Plan, List<Slot> Slots)> DayAsync(DateOnly date, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var plan = TimetableSettingsService.Plan(s, date.DayOfWeek);
        var cal = await calendar.RangeAsync(date, date, ct);
        if (cal.Holiday(date) is { } h) return ("holiday", h, plan, []);
        if (!cal.IsWorkingDay(date)) return ("weekend", null, plan, []);
        var versions = await lookup.VersionsAsync(null, date, date, ct);
        var ids = versions.Select(v => v.Id).ToList();
        var rows = await db.TimetablePeriods.AsNoTracking().Where(p => ids.Contains(p.TimetableId) && p.Day == date.DayOfWeek && p.SubjectId != null && p.PeriodNumber <= plan.Periods.Count)
            .Select(p => new Slot(p.Id, p.TimetableId, p.Timetable.SectionId, p.PeriodNumber, p.SubjectId, p.TeacherId)).ToListAsync(ct);
        rows = rows.Where(r => TimetableLookup.On(versions, r.SectionId, date)?.Id == r.TimetableId).ToList();
        return ("working", null, plan, rows);
    }

    /// <summary>Teachers away on a date, with why. Half-day leave is flagged; all their periods are still listed.</summary>
    private async Task<Dictionary<Guid, (string Why, bool Half)>> AwayAsync(DateOnly date, CancellationToken ct)
    {
        var leave = await db.EmployeeLeaves.AsNoTracking()
            .Where(l => l.EmployeeType == EmployeeType.Teacher && l.Status == LeaveStatus.Approved && l.FromDate <= date && l.ToDate >= date)
            .Select(l => new { l.EmployeeId, l.LeaveType.Name, l.IsHalfDay }).ToListAsync(ct);
        var marked = await db.EmployeeAttendance.AsNoTracking()
            .Where(a => a.EmployeeType == EmployeeType.Teacher && a.Date == date && (a.Status == AttendanceStatus.Absent || a.Status == AttendanceStatus.Leave || a.Status == AttendanceStatus.HalfDay))
            .Select(a => new { a.EmployeeId, a.Status }).ToListAsync(ct);
        var map = new Dictionary<Guid, (string, bool)>();
        foreach (var l in leave) map[l.EmployeeId] = (l.Name, l.IsHalfDay);
        foreach (var m in marked)
            if (!map.ContainsKey(m.EmployeeId)) map[m.EmployeeId] = (m.Status == AttendanceStatus.Absent ? "Absent" : m.Status == AttendanceStatus.HalfDay ? "Half day" : "On leave", m.Status == AttendanceStatus.HalfDay);
        return map;
    }

    public async Task<SubstitutionDay> DayViewAsync(DateOnly? date, CancellationToken ct)
    {
        access.EnsureRead();
        if (!await access.IsStaffAsync(ct)) throw new ForbiddenException();
        var today = await calendar.TodayAsync(ct);
        var d = date ?? today;
        var (kind, holiday, plan, slots) = await DayAsync(d, ct);
        var away = kind == "working" ? await AwayAsync(d, ct) : [];
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.Date == d)
            .Select(c => new { c.Id, c.TimetablePeriodId, c.SubstituteTeacherId, c.OriginalTeacherId, c.Reason }).ToListAsync(ct);
        var teacherIds = slots.Where(s => s.TeacherId != null).Select(s => s.TeacherId!.Value).Concat(away.Keys).Concat(covers.Select(c => c.SubstituteTeacherId)).Concat(covers.Select(c => c.OriginalTeacherId));
        var teachers = await lookup.TeacherNamesAsync(teacherIds, ct);
        var sections = await lookup.SectionNamesAsync(slots.Select(s => s.SectionId), ct);
        var subjects = await lookup.SubjectsAsync(slots.Where(s => s.SubjectId != null).Select(s => s.SubjectId!.Value), ct);

        CoverNeed Need(Slot s)
        {
            var pt = plan.Periods[s.Period - 1];
            var c = covers.FirstOrDefault(x => x.TimetablePeriodId == s.PeriodId);
            return new CoverNeed(s.PeriodId, s.Period, pt.Start, pt.End, s.SectionId, sections.GetValueOrDefault(s.SectionId) ?? "", s.SubjectId,
                s.SubjectId is { } sid ? subjects.GetValueOrDefault(sid).Name : null, s.TeacherId ?? Guid.Empty, s.TeacherId is { } t ? teachers.GetValueOrDefault(t) ?? "" : "",
                c is null ? null : new SubstituteInfo(c.Id, c.SubstituteTeacherId, teachers.GetValueOrDefault(c.SubstituteTeacherId) ?? "", c.OriginalTeacherId, teachers.GetValueOrDefault(c.OriginalTeacherId) ?? "", c.Reason));
        }

        var absent = away.Select(a => new AbsentTeacher(a.Key, teachers.GetValueOrDefault(a.Key) ?? "", a.Value.Why, a.Value.Half,
                slots.Where(s => s.TeacherId == a.Key).OrderBy(s => s.Period).Select(Need).ToList()))
            .Where(a => a.Periods.Count > 0 || covers.Any(c => c.OriginalTeacherId == a.TeacherId)).OrderBy(a => a.Name).ToList();
        var others = slots.Where(s => s.TeacherId is { } t && !away.ContainsKey(t) && covers.Any(c => c.TimetablePeriodId == s.PeriodId))
            .OrderBy(s => s.Period).Select(Need).ToList();
        var needed = absent.Sum(a => a.Periods.Count) + others.Count;
        var covered = absent.Sum(a => a.Periods.Count(p => p.Cover is not null)) + others.Count;
        return new SubstitutionDay(d, kind, holiday, d < today, absent, others, needed, covered, access.CanManage && d >= today);
    }

    /// <summary>A present teacher's periods on a date, for covering a class when the teacher is busy elsewhere.</summary>
    public async Task<IReadOnlyList<CoverNeed>> TeacherPeriodsAsync(Guid teacherId, DateOnly date, CancellationToken ct)
    {
        access.EnsureManage();
        var (_, _, plan, slots) = await DayAsync(date, ct);
        var mine = slots.Where(s => s.TeacherId == teacherId).OrderBy(s => s.Period).ToList();
        var mineIds = mine.Select(m => m.PeriodId).ToList();
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.Date == date && mineIds.Contains(c.TimetablePeriodId))
            .Select(c => new { c.Id, c.TimetablePeriodId, c.SubstituteTeacherId, c.OriginalTeacherId, c.Reason }).ToListAsync(ct);
        var teachers = await lookup.TeacherNamesAsync(covers.Select(c => c.SubstituteTeacherId).Append(teacherId), ct);
        var sections = await lookup.SectionNamesAsync(mine.Select(s => s.SectionId), ct);
        var subjects = await lookup.SubjectsAsync(mine.Where(s => s.SubjectId != null).Select(s => s.SubjectId!.Value), ct);
        return mine.Select(s =>
        {
            var pt = plan.Periods[s.Period - 1];
            var c = covers.FirstOrDefault(x => x.TimetablePeriodId == s.PeriodId);
            return new CoverNeed(s.PeriodId, s.Period, pt.Start, pt.End, s.SectionId, sections.GetValueOrDefault(s.SectionId) ?? "", s.SubjectId,
                s.SubjectId is { } sid ? subjects.GetValueOrDefault(sid).Name : null, teacherId, teachers.GetValueOrDefault(teacherId) ?? "",
                c is null ? null : new SubstituteInfo(c.Id, c.SubstituteTeacherId, teachers.GetValueOrDefault(c.SubstituteTeacherId) ?? "", teacherId, teachers.GetValueOrDefault(teacherId) ?? "", c.Reason));
        }).ToList();
    }

    /// <summary>
    /// Teachers free in a period on a date: not teaching then, not already covering then, and not away that day. Ranked:
    /// teaches this section, teaches this subject, fewest periods that day, fewest covers this week.
    /// </summary>
    public async Task<IReadOnlyList<FreeTeacher>> FreeTeachersAsync(Guid timetablePeriodId, DateOnly date, CancellationToken ct)
    {
        access.EnsureManage();
        var (_, _, _, slots) = await DayAsync(date, ct);
        var target = slots.FirstOrDefault(s => s.PeriodId == timetablePeriodId) ?? throw new BusinessRuleException("That period doesn't run on this date.");
        var away = await AwayAsync(date, ct);
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.Date == date).Select(c => new { c.TimetablePeriodId, c.SubstituteTeacherId, c.PeriodNumber, c.OriginalTeacherId }).ToListAsync(ct);
        var weekStart = TimetableViewService.WeekStart(date);
        var weekCovers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.Date >= weekStart && c.Date <= weekStart.AddDays(6))
            .GroupBy(c => c.SubstituteTeacherId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var session = await db.AcademicSessions.AsNoTracking().Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var assignments = await db.TeacherAssignments.AsNoTracking().Where(a => a.AcademicSessionId == session).Select(a => new { a.TeacherId, a.SectionId, a.SubjectId }).ToListAsync(ct);
        var teachers = await db.Teachers.AsNoTracking().Where(t => t.IsActive).Select(t => new { t.Id, t.FullName, t.Specialization }).ToListAsync(ct);

        // A teacher whose own period is being covered by someone else is free in it.
        var coveredAway = covers.Select(c => (c.OriginalTeacherId, c.PeriodNumber)).ToHashSet();
        var busy = slots.Where(s => s.Period == target.Period && s.TeacherId is { } t && !coveredAway.Contains((t, s.Period))).Select(s => s.TeacherId!.Value)
            .Concat(covers.Where(c => c.PeriodNumber == target.Period && c.TimetablePeriodId != timetablePeriodId).Select(c => c.SubstituteTeacherId)).ToHashSet();
        return teachers.Where(t => !busy.Contains(t.Id) && !away.ContainsKey(t.Id) && t.Id != target.TeacherId)
            .Select(t => new FreeTeacher(t.Id, t.FullName, t.Specialization,
                slots.Count(s => s.TeacherId == t.Id) + covers.Count(c => c.SubstituteTeacherId == t.Id), weekCovers.GetValueOrDefault(t.Id),
                assignments.Any(a => a.TeacherId == t.Id && a.SectionId == target.SectionId), assignments.Any(a => a.TeacherId == t.Id && a.SubjectId == target.SubjectId)))
            .OrderByDescending(t => t.TeachesSection).ThenByDescending(t => t.TeachesSubject).ThenBy(t => t.PeriodsToday).ThenBy(t => t.CoversThisWeek).ThenBy(t => t.Name).ToList();
    }

    public async Task<SubstitutionDay> AssignAsync(AssignSubstituteRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var today = await calendar.TodayAsync(ct);
        if (req.Date < today) throw new BusinessRuleException("Cover can be arranged for today or later.");
        var (_, _, plan, slots) = await DayAsync(req.Date, ct);
        var target = slots.FirstOrDefault(s => s.PeriodId == req.TimetablePeriodId) ?? throw new BusinessRuleException("That period doesn't run on this date.");
        if (target.TeacherId is null) throw new BusinessRuleException("This period has no teacher to cover.");
        var free = await FreeTeachersAsync(req.TimetablePeriodId, req.Date, ct);
        if (free.All(f => f.TeacherId != req.SubstituteTeacherId))
            throw new BusinessRuleException("That teacher isn't free in this period (teaching, covering another class, or away).");

        var row = await db.SubstituteAssignments.FirstOrDefaultAsync(c => c.TimetablePeriodId == req.TimetablePeriodId && c.Date == req.Date, ct);
        var previous = row?.SubstituteTeacherId;
        if (row is null)
        {
            row = new SubstituteAssignment { TimetablePeriodId = target.PeriodId, Date = req.Date, SectionId = target.SectionId, PeriodNumber = target.Period, SubjectId = target.SubjectId,
                OriginalTeacherId = target.TeacherId.Value, SubstituteTeacherId = req.SubstituteTeacherId };
            db.SubstituteAssignments.Add(row);
        }
        row.SubstituteTeacherId = req.SubstituteTeacherId;
        row.Reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();

        var users = await db.Teachers.Where(t => t.Id == req.SubstituteTeacherId && t.UserId != null).Select(t => t.UserId!.Value).ToListAsync(ct);
        var section = (await lookup.SectionNamesAsync([target.SectionId], ct)).GetValueOrDefault(target.SectionId);
        var subject = target.SubjectId is { } sid ? (await lookup.SubjectsAsync([sid], ct)).GetValueOrDefault(sid).Name : null;
        var pt = plan.Periods[target.Period - 1];
        var when = $"{req.Date:ddd d MMM}, period {target.Period} ({pt.Start:HH\\:mm}–{pt.End:HH\\:mm})";
        await notices.AddAsync(users, new Notice("SUBSTITUTION_ASSIGNED",
            $"Cover {section}", $"{when}{(subject is null ? "" : $" · {subject}")}{(row.Reason is null ? "" : $" · {row.Reason}")}",
            $"{section} की कक्षा लें", $"{req.Date:dd/MM}, पीरियड {target.Period} ({pt.Start:HH\\:mm}–{pt.End:HH\\:mm}){(subject is null ? "" : $" · {subject}")}",
            new { substitutionDate = req.Date, timetablePeriodId = target.PeriodId, teacher = req.SubstituteTeacherId, at = DateTime.UtcNow.Ticks }), ct);
        if (previous is { } p && p != req.SubstituteTeacherId)
        {
            var prevUsers = await db.Teachers.Where(t => t.Id == p && t.UserId != null).Select(t => t.UserId!.Value).ToListAsync(ct);
            await notices.AddAsync(prevUsers, new Notice("SUBSTITUTION_CANCELLED", $"Cover cancelled: {section}", when, $"कक्षा रद्द: {section}", when,
                new { substitutionDate = req.Date, timetablePeriodId = target.PeriodId, teacher = p, cancelled = true, at = DateTime.UtcNow.Ticks }), ct);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new BusinessRuleException("That teacher was just given another class in this period. Refresh and choose again."); }
        return await DayViewAsync(req.Date, ct);
    }

    public async Task<SubstitutionDay> CancelAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var row = await db.SubstituteAssignments.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Substitution");
        if (row.Date < await calendar.TodayAsync(ct)) throw new BusinessRuleException("Past cover is kept as a record.");
        var users = await db.Teachers.Where(t => t.Id == row.SubstituteTeacherId && t.UserId != null).Select(t => t.UserId!.Value).ToListAsync(ct);
        var section = (await lookup.SectionNamesAsync([row.SectionId], ct)).GetValueOrDefault(row.SectionId);
        var when = $"{row.Date:ddd d MMM}, period {row.PeriodNumber}";
        await notices.AddAsync(users, new Notice("SUBSTITUTION_CANCELLED", $"Cover cancelled: {section}", when, $"कक्षा रद्द: {section}", when,
            new { substitutionDate = row.Date, timetablePeriodId = row.TimetablePeriodId, teacher = row.SubstituteTeacherId, cancelled = true, at = DateTime.UtcNow.Ticks }), ct);
        db.SubstituteAssignments.Remove(row);
        await db.SaveChangesAsync(ct);
        return await DayViewAsync(row.Date, ct);
    }
}
