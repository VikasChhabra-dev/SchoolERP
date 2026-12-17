using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;

namespace SchoolERP.Application.Timetabling;

/// <summary>
/// Timetables as people live them on real dates: the version in force each day, holidays, short days and the day's
/// substitutions. Used by the website, the apps and the dashboards.
/// </summary>
public sealed class TimetableViewService(IAppDbContext db, TimetableAccess access, TimetableSettingsService settings, TimetableLookup lookup, AttendanceCalendar calendar)
{
    public static DateOnly WeekStart(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    // ---------------- Section ----------------

    public async Task<WeekView> SectionWeekAsync(Guid sectionId, DateOnly? date, CancellationToken ct)
    {
        await access.EnsureCanSeeSectionAsync(sectionId, ct);
        var today = await calendar.TodayAsync(ct);
        var start = WeekStart(date ?? today);
        var days = await SectionDaysAsync(sectionId, start, start.AddDays(6), ct);
        var info = await db.Sections.AsNoTracking().Where(s => s.Id == sectionId)
            .Select(s => new { Title = s.Class.Name + " " + s.Name, s.RoomNumber, s.ClassTeacherId, Session = s.AcademicSession.Name }).FirstAsync(ct);
        var ctName = info.ClassTeacherId is { } t ? (await lookup.TeacherNamesAsync([t], ct)).GetValueOrDefault(t) : null;
        var subtitle = string.Join(" · ", new[] { info.Session, ctName is null ? null : $"Class teacher {ctName}", info.RoomNumber is null ? null : $"Room {info.RoomNumber}" }.Where(x => x is not null));
        return new WeekView("section", sectionId, info.Title, subtitle, start, today, days, days.Sum(d => d.Periods.Count), days.Any(d => d.Kind != "no-timetable" && d.Periods.Count > 0));
    }

    /// <summary>A section's days from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public async Task<List<WeekDay>> SectionDaysAsync(Guid sectionId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var cal = await calendar.RangeAsync(from, to, ct);
        var session = await db.Sections.AsNoTracking().Where(x => x.Id == sectionId).Select(x => new { x.AcademicSession.StartDate, x.AcademicSession.EndDate }).FirstAsync(ct);
        var versions = await lookup.VersionsAsync([sectionId], from, to, ct);
        var periods = await lookup.PeriodsAsync(versions.Select(v => v.Id).ToList(), ct);
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.SectionId == sectionId && c.Date >= from && c.Date <= to)
            .Select(c => new { c.Id, c.TimetablePeriodId, c.Date, c.SubstituteTeacherId, c.OriginalTeacherId, c.Reason }).ToListAsync(ct);
        var teacherIds = periods.Where(p => p.TeacherId != null).Select(p => p.TeacherId!.Value).Concat(covers.Select(c => c.SubstituteTeacherId)).Concat(covers.Select(c => c.OriginalTeacherId));
        var teachers = await lookup.TeacherNamesAsync(teacherIds, ct);
        var subjects = await lookup.SubjectsAsync(periods.Select(p => p.SubjectId!.Value), ct);

        var list = new List<WeekDay>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var plan = TimetableSettingsService.Plan(s, d.DayOfWeek);
            var kind = d < session.StartDate || d > session.EndDate ? "outside-session" : cal.Holiday(d) is not null ? "holiday" : !cal.IsWorkingDay(d) ? "weekend" : "working";
            var v = TimetableLookup.On(versions, sectionId, d);
            if (kind == "working" && v is null) kind = "no-timetable";
            var cells = new List<WeekCell>();
            if (kind == "working" && v is not null)
                foreach (var pt in plan.Periods)
                {
                    var p = periods.FirstOrDefault(x => x.TimetableId == v.Id && x.Day == d.DayOfWeek && x.Period == pt.Number);
                    if (p is null) { cells.Add(new WeekCell(pt.Number, pt.Label, pt.Start, pt.End, null, null, null, null, null, null, null, sectionId, null, null, false, false)); continue; }
                    var c = covers.FirstOrDefault(x => x.TimetablePeriodId == p.Id && x.Date == d);
                    var sub = subjects.GetValueOrDefault(p.SubjectId!.Value);
                    cells.Add(new WeekCell(pt.Number, pt.Label, pt.Start, pt.End, p.Id, p.SubjectId, sub.Code, sub.Name, p.TeacherId, p.TeacherId is { } t ? teachers.GetValueOrDefault(t) : null,
                        p.Room, sectionId, null,
                        c is null ? null : new SubstituteInfo(c.Id, c.SubstituteTeacherId, teachers.GetValueOrDefault(c.SubstituteTeacherId) ?? "", c.OriginalTeacherId, teachers.GetValueOrDefault(c.OriginalTeacherId) ?? "", c.Reason),
                        false, c is not null));
                }
            list.Add(new WeekDay(d, d.DayOfWeek, kind, cal.Holiday(d), plan.IsShort, kind == "working" ? plan.Slots : [], cells));
        }
        return list;
    }

    // ---------------- Teacher ----------------

    public async Task<WeekView> TeacherWeekAsync(Guid teacherId, DateOnly? date, CancellationToken ct)
    {
        await access.EnsureCanSeeTeacherAsync(teacherId, ct);
        var today = await calendar.TodayAsync(ct);
        var start = WeekStart(date ?? today);
        var days = await TeacherDaysAsync(teacherId, start, start.AddDays(6), ct);
        var t = await db.Teachers.AsNoTracking().Where(x => x.Id == teacherId).Select(x => new { x.FullName, x.Specialization, x.Designation }).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Teacher");
        return new WeekView("teacher", teacherId, t.FullName, string.Join(" · ", new[] { t.Designation, t.Specialization }.Where(x => !string.IsNullOrWhiteSpace(x))), start, today, days,
            days.Sum(d => d.Periods.Count(p => !p.IsCoveredByOther)), days.Any(d => d.Periods.Count > 0));
    }

    /// <summary>A teacher's own periods (marked when someone else covers them) plus the classes they cover for others.</summary>
    public async Task<List<WeekDay>> TeacherDaysAsync(Guid teacherId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var cal = await calendar.RangeAsync(from, to, ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct);
        var versions = await lookup.VersionsAsync(null, from, to, ct);
        var versionIds = versions.Select(v => v.Id).ToList();
        var own = await db.TimetablePeriods.AsNoTracking().Where(p => p.TeacherId == teacherId && p.SubjectId != null && versionIds.Contains(p.TimetableId))
            .Select(p => new TimetableLookup.PeriodRow(p.Id, p.TimetableId, p.Timetable.SectionId, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToListAsync(ct);
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => (c.SubstituteTeacherId == teacherId || c.OriginalTeacherId == teacherId) && c.Date >= from && c.Date <= to)
            .Select(c => new { c.Id, c.TimetablePeriodId, c.Date, c.SectionId, c.PeriodNumber, c.SubjectId, c.SubstituteTeacherId, c.OriginalTeacherId, c.Reason, Room = c.TimetablePeriod.Room }).ToListAsync(ct);
        var sections = await lookup.SectionNamesAsync(own.Select(o => o.SectionId).Concat(covers.Select(c => c.SectionId)), ct);
        var teachers = await lookup.TeacherNamesAsync(covers.Select(c => c.SubstituteTeacherId).Concat(covers.Select(c => c.OriginalTeacherId)).Append(teacherId), ct);
        var subjects = await lookup.SubjectsAsync(own.Select(o => o.SubjectId!.Value).Concat(covers.Where(c => c.SubjectId != null).Select(c => c.SubjectId!.Value)), ct);

        var list = new List<WeekDay>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var plan = TimetableSettingsService.Plan(s, d.DayOfWeek);
            var kind = session is not null && (d < session.StartDate || d > session.EndDate) ? "outside-session" : cal.Holiday(d) is not null ? "holiday" : !cal.IsWorkingDay(d) ? "weekend" : "working";
            var cells = new List<WeekCell>();
            if (kind == "working")
                foreach (var pt in plan.Periods)
                {
                    var p = own.FirstOrDefault(x => x.Day == d.DayOfWeek && x.Period == pt.Number && TimetableLookup.On(versions, x.SectionId, d)?.Id == x.TimetableId);
                    var coverFor = covers.FirstOrDefault(c => c.SubstituteTeacherId == teacherId && c.Date == d && c.PeriodNumber == pt.Number);
                    if (p is not null)
                    {
                        var away = covers.FirstOrDefault(c => c.TimetablePeriodId == p.Id && c.Date == d && c.OriginalTeacherId == teacherId);
                        var sub = subjects.GetValueOrDefault(p.SubjectId!.Value);
                        cells.Add(new WeekCell(pt.Number, pt.Label, pt.Start, pt.End, p.Id, p.SubjectId, sub.Code, sub.Name, teacherId, teachers.GetValueOrDefault(teacherId), p.Room,
                            p.SectionId, sections.GetValueOrDefault(p.SectionId),
                            away is null ? null : new SubstituteInfo(away.Id, away.SubstituteTeacherId, teachers.GetValueOrDefault(away.SubstituteTeacherId) ?? "", teacherId, teachers.GetValueOrDefault(teacherId) ?? "", away.Reason),
                            false, away is not null));
                    }
                    if (coverFor is not null)
                    {
                        var sub = coverFor.SubjectId is { } sid ? subjects.GetValueOrDefault(sid) : default;
                        cells.Add(new WeekCell(pt.Number, pt.Label, pt.Start, pt.End, coverFor.TimetablePeriodId, coverFor.SubjectId, sub.Code, sub.Name, teacherId, teachers.GetValueOrDefault(teacherId),
                            coverFor.Room, coverFor.SectionId, sections.GetValueOrDefault(coverFor.SectionId),
                            new SubstituteInfo(coverFor.Id, teacherId, teachers.GetValueOrDefault(teacherId) ?? "", coverFor.OriginalTeacherId, teachers.GetValueOrDefault(coverFor.OriginalTeacherId) ?? "", coverFor.Reason),
                            true, false));
                    }
                }
            list.Add(new WeekDay(d, d.DayOfWeek, kind, cal.Holiday(d), plan.IsShort, kind == "working" ? plan.Slots : [], cells));
        }
        return list;
    }

    // ---------------- Today (apps, dashboards) ----------------

    /// <summary>Today's periods for a student (studentId given: the student, or a parent's child) or for the signed-in teacher.</summary>
    public async Task<TodayView> TodayAsync(Guid? studentId, DateOnly? date, CancellationToken ct)
    {
        access.EnsureRead();
        var today = await calendar.TodayAsync(ct);
        var d = date ?? today;
        WeekDay day; string title;
        if (studentId is { } sid)
        {
            var sectionId = await access.SectionOfStudentAsync(sid, ct);
            day = (await SectionDaysAsync(sectionId, d, d, ct))[0];
            title = (await lookup.SectionNamesAsync([sectionId], ct)).GetValueOrDefault(sectionId) ?? "";
        }
        else
        {
            var teacherId = await access.TeacherIdAsync(ct) ?? throw new BusinessRuleException("Choose a student, or sign in as a teacher.");
            day = (await TeacherDaysAsync(teacherId, d, d, ct))[0];
            title = (await lookup.TeacherNamesAsync([teacherId], ct)).GetValueOrDefault(teacherId) ?? "";
        }
        var now = TimeOnly.FromDateTime(await calendar.LocalNowAsync(ct));
        int? current = null, next = null;
        if (d == today && day.Kind == "working")
        {
            var cells = day.Periods.Where(p => p.SubjectId != null && !p.IsCoveredByOther).OrderBy(p => p.Start).ToList();
            current = cells.FirstOrDefault(p => p.Start <= now && now < p.End)?.Period;
            next = cells.FirstOrDefault(p => p.Start > now)?.Period;
        }
        return new TodayView(d, day.Kind, day.Holiday, title, day.Periods, current, next, now);
    }
}
