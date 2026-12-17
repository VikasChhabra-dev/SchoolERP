using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;

namespace SchoolERP.Application.Timetabling;

/// <summary>A weekly grid ready to print: one row per bell-schedule slot, one column per working day.</summary>
public sealed record TimetablePrint(string Title, string? Subtitle, string? Note, IReadOnlyList<DayOfWeek> Days, IReadOnlyList<PrintRow> Rows, string Footer);

public sealed record PrintRow(string Label, string Time, bool IsBreak, IReadOnlyList<PrintCell?> Cells);

public sealed record PrintCell(string Main, string? Sub, bool NotHeld = false);

public interface ITimetablePdf
{
    byte[] Render(TimetablePrint print, SchoolHeader school);
}

/// <summary>Teacher workload, subject coverage, Excel exports and printable timetables.</summary>
public sealed class TimetableReportService(IAppDbContext db, TimetableAccess access, TimetableSettingsService settings, TimetableLookup lookup,
    AttendanceCalendar calendar, ISpreadsheet sheets, ITimetablePdf pdf, SchoolHeaderProvider header)
{
    private async Task<(Guid Id, string Name)?> SessionAsync(CancellationToken ct) =>
        await db.AcademicSessions.AsNoTracking().Where(s => s.IsCurrent).Select(s => new ValueTuple<Guid, string>(s.Id, s.Name)).FirstOrDefaultAsync(ct);

    private async Task EnsureOfficeAsync(CancellationToken ct)
    {
        access.EnsureRead();
        if (!access.CanManage && !(await access.IsStaffAsync(ct) && await access.TeacherIdAsync(ct) is null)) throw new ForbiddenException();
    }

    // ---------------- Teacher load ----------------

    public async Task<TeacherLoadReport> TeacherLoadAsync(DateOnly? date, CancellationToken ct)
    {
        await EnsureOfficeAsync(ct);
        var d = date ?? await calendar.TodayAsync(ct);
        var days = await settings.DaysAsync(ct);
        var versions = await lookup.VersionsAsync(null, d, DateOnly.MaxValue, ct);
        var inForce = versions.GroupBy(v => v.SectionId).Select(g => TimetableLookup.On(g, g.Key, d) ?? g.MinBy(v => v.From)!).Select(v => v.Id).ToList();
        var periods = await lookup.PeriodsAsync(inForce, ct);
        var monthStart = new DateOnly(d.Year, d.Month, 1);
        var covers = await db.SubstituteAssignments.AsNoTracking().Where(c => c.Date >= monthStart && c.Date < monthStart.AddMonths(1))
            .Select(c => new { c.SubstituteTeacherId, c.OriginalTeacherId }).ToListAsync(ct);
        var teachers = await db.Teachers.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.FullName).Select(t => new { t.Id, t.FullName, t.Specialization }).ToListAsync(ct);
        var total = days.Sum(x => x.Periods.Count);
        var rows = teachers.Select(t =>
        {
            var mine = periods.Where(p => p.TeacherId == t.Id && days.Any(x => x.Day == p.Day && p.Period <= x.Periods.Count)).ToList();
            var byDay = days.Select(x => mine.Count(p => p.Day == x.Day)).ToList();
            return new TeacherLoad(t.Id, t.FullName, t.Specialization, mine.Count, byDay.DefaultIfEmpty(0).Max(), byDay,
                mine.Select(p => p.SectionId).Distinct().Count(), mine.Select(p => p.SubjectId).Distinct().Count(), total - mine.Count,
                covers.Count(c => c.SubstituteTeacherId == t.Id), covers.Count(c => c.OriginalTeacherId == t.Id));
        }).OrderByDescending(r => r.PeriodsPerWeek).ThenBy(r => r.Name).ToList();
        return new TeacherLoadReport(d, days.Select(x => x.Day).ToList(), total, rows);
    }

    public async Task<(byte[] Content, string FileName)> TeacherLoadExcelAsync(DateOnly? date, CancellationToken ct)
    {
        var r = await TeacherLoadAsync(date, ct);
        var headers = new List<string> { "Teacher", "Specialisation", "Periods / week" }.Concat(r.Days.Select(d => d.ToString()[..3]))
            .Concat(["Most in a day", "Sections", "Subjects", "Free periods", "Covers this month", "Covered for this month"]).ToList();
        var rows = r.Teachers.Select(t => (IReadOnlyList<object?>)new List<object?> { t.Name, t.Specialization, t.PeriodsPerWeek }.Concat(t.ByDay.Cast<object?>())
            .Concat([t.MaxPerDay, t.Sections, t.Subjects, t.FreePerWeek, t.CoversThisMonth, t.CoveredForThisMonth]).ToList()).ToList();
        return (sheets.Write([new Sheet("Teacher load", headers, rows, [$"Timetables in force on {r.Date:dd MMM yyyy}. {r.TeachingPeriodsPerWeek} teaching periods a week."])]),
            $"teacher-load-{r.Date:yyyy-MM-dd}.xlsx");
    }

    // ---------------- Coverage ----------------

    /// <summary>Periods planned per subject against what the class needs (periods per week), for every section.</summary>
    public async Task<CoverageReport> CoverageAsync(DateOnly? date, CancellationToken ct)
    {
        await EnsureOfficeAsync(ct);
        var d = date ?? await calendar.TodayAsync(ct);
        var session = await SessionAsync(ct);
        if (session is null) return new CoverageReport(d, 0, 0, 0, []);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == session.Value.Id).OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name)
            .Select(s => new { s.Id, s.ClassId, Label = s.Class.Name + " " + s.Name }).ToListAsync(ct);
        var versions = await lookup.VersionsAsync(sections.Select(s => s.Id).ToList(), d, DateOnly.MaxValue, ct);
        var inForce = sections.Select(s => TimetableLookup.On(versions, s.Id, d) ?? versions.Where(v => v.SectionId == s.Id).MinBy(v => v.From)).Where(v => v is not null).Select(v => v!).ToList();
        var periods = await lookup.PeriodsAsync(inForce.Select(v => v.Id).ToList(), ct);
        var required = await db.ClassSubjects.AsNoTracking().Where(c => c.AcademicSessionId == session.Value.Id)
            .Select(c => new { c.ClassId, c.SubjectId, c.Subject.Name, c.PeriodsPerWeek }).ToListAsync(ct);
        var assignments = await db.TeacherAssignments.AsNoTracking().Where(a => a.AcademicSessionId == session.Value.Id)
            .Select(a => new { a.SectionId, a.SubjectId, a.Teacher.FullName }).ToListAsync(ct);
        var rows = new List<CoverageRow>();
        foreach (var s in sections)
            foreach (var r in required.Where(r => r.ClassId == s.ClassId).OrderBy(r => r.Name))
            {
                var planned = periods.Count(p => p.SectionId == s.Id && p.SubjectId == r.SubjectId);
                var teachers = string.Join(", ", assignments.Where(a => a.SectionId == s.Id && a.SubjectId == r.SubjectId).Select(a => a.FullName));
                rows.Add(new CoverageRow(s.Id, s.Label, r.SubjectId, r.Name, r.PeriodsPerWeek, planned, teachers.Length == 0 ? null : teachers));
            }
        return new CoverageReport(d, sections.Count, inForce.Select(v => v.SectionId).Distinct().Count(), rows.Count(r => r.Planned < r.Required), rows);
    }

    public async Task<(byte[] Content, string FileName)> CoverageExcelAsync(DateOnly? date, CancellationToken ct)
    {
        var r = await CoverageAsync(date, ct);
        var rows = r.Rows.Select(x => (IReadOnlyList<object?>)[x.Section, x.Subject, x.Required, x.Planned, x.Planned - x.Required, x.Teachers ?? "— not assigned —"]).ToList();
        return (sheets.Write([new Sheet("Coverage", ["Section", "Subject", "Needed / week", "Planned", "Difference", "Teachers"], rows,
            [$"Timetables in force on {r.Date:dd MMM yyyy} (or the next one published). {r.ShortRows} subject rows have fewer periods than needed."])]), $"timetable-coverage-{r.Date:yyyy-MM-dd}.xlsx");
    }

    // ---------------- Printable timetables ----------------

    public async Task<(byte[] Content, string FileName)> SectionPdfAsync(Guid sectionId, DateOnly? date, CancellationToken ct)
    {
        await access.EnsureCanSeeSectionAsync(sectionId, ct);
        var d = date ?? await calendar.TodayAsync(ct);
        var versions = await lookup.VersionsAsync([sectionId], d, DateOnly.MaxValue, ct);
        var v = TimetableLookup.On(versions, sectionId, d) ?? versions.MinBy(x => x.From) ?? throw new BusinessRuleException("This section has no published timetable.");
        var periods = await lookup.PeriodsAsync([v.Id], ct);
        var teachers = await lookup.TeacherNamesAsync(periods.Where(p => p.TeacherId != null).Select(p => p.TeacherId!.Value), ct);
        var subjects = await lookup.SubjectsAsync(periods.Select(p => p.SubjectId!.Value), ct);
        var info = await db.Sections.AsNoTracking().Where(s => s.Id == sectionId)
            .Select(s => new { Title = s.Class.Name + " " + s.Name, s.RoomNumber, s.ClassTeacherId, Session = s.AcademicSession.Name }).FirstAsync(ct);
        var ctName = info.ClassTeacherId is { } t ? (await lookup.TeacherNamesAsync([t], ct)).GetValueOrDefault(t) : null;
        var print = await GridAsync($"Timetable · {info.Title}",
            string.Join(" · ", new[] { info.Session, ctName is null ? null : $"Class teacher: {ctName}", info.RoomNumber is null ? null : $"Room {info.RoomNumber}" }.Where(x => x is not null)),
            $"In force from {v.From:dd MMM yyyy}{(v.To is { } to ? $" to {to:dd MMM yyyy}" : "")}",
            (day, period) => periods.FirstOrDefault(p => p.Day == day && p.Period == period) is { } p
                ? new PrintCell(subjects.GetValueOrDefault(p.SubjectId!.Value).Name, string.Join(" · ", new[] { p.TeacherId is { } tid ? teachers.GetValueOrDefault(tid) : null, p.Room }.Where(x => x is not null)))
                : null, ct);
        return (pdf.Render(print, await header.GetAsync(ct)), $"timetable-{info.Title.Replace(' ', '-').ToLowerInvariant()}.pdf");
    }

    public async Task<(byte[] Content, string FileName)> TeacherPdfAsync(Guid teacherId, DateOnly? date, CancellationToken ct)
    {
        await access.EnsureCanSeeTeacherAsync(teacherId, ct);
        var d = date ?? await calendar.TodayAsync(ct);
        var versions = await lookup.VersionsAsync(null, d, DateOnly.MaxValue, ct);
        var inForce = versions.GroupBy(v => v.SectionId).Select(g => TimetableLookup.On(g, g.Key, d) ?? g.MinBy(v => v.From)!).Select(v => v.Id).ToList();
        var periods = (await lookup.PeriodsAsync(inForce, ct)).Where(p => p.TeacherId == teacherId).ToList();
        var sections = await lookup.SectionNamesAsync(periods.Select(p => p.SectionId), ct);
        var subjects = await lookup.SubjectsAsync(periods.Select(p => p.SubjectId!.Value), ct);
        var t = await db.Teachers.AsNoTracking().Where(x => x.Id == teacherId).Select(x => new { x.FullName, x.Designation, x.Specialization }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Teacher");
        var print = await GridAsync($"Timetable · {t.FullName}", string.Join(" · ", new[] { t.Designation, t.Specialization }.Where(x => !string.IsNullOrWhiteSpace(x))),
            $"{periods.Count} periods a week · timetables in force on {d:dd MMM yyyy}",
            (day, period) => periods.FirstOrDefault(p => p.Day == day && p.Period == period) is { } p
                ? new PrintCell(sections.GetValueOrDefault(p.SectionId) ?? "", string.Join(" · ", new[] { subjects.GetValueOrDefault(p.SubjectId!.Value).Name, p.Room }.Where(x => x is not null)))
                : null, ct);
        return (pdf.Render(print, await header.GetAsync(ct)), $"timetable-{t.FullName.Replace(' ', '-').ToLowerInvariant()}.pdf");
    }

    /// <summary>Rows follow the normal day's bell schedule; on short days, periods that don't run are marked.</summary>
    private async Task<TimetablePrint> GridAsync(string title, string? subtitle, string note, Func<DayOfWeek, int, PrintCell?> cell, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var days = await settings.DaysAsync(ct);
        var rows = new List<PrintRow>();
        var n = 0;
        foreach (var slot in s.Slots.OrderBy(x => x.Start))
        {
            if (slot.IsBreak) { rows.Add(new PrintRow(slot.Label, $"{slot.Start:HH\\:mm}–{slot.End:HH\\:mm}", true, days.Select(_ => (PrintCell?)null).ToList())); continue; }
            n++;
            var number = n;
            rows.Add(new PrintRow(slot.Label, $"{slot.Start:HH\\:mm}–{slot.End:HH\\:mm}", false,
                days.Select(d => number > d.Periods.Count ? new PrintCell("—", null, true) : cell(d.Day, number)).ToList()));
        }
        var shortNote = days.Where(d => d.IsShort).Select(d => $"{d.Day}: {d.Periods.Count} periods, {d.Slots.First().Start:HH\\:mm}–{d.Slots.Last().End:HH\\:mm}").ToList();
        return new TimetablePrint(title, subtitle, shortNote.Count == 0 ? note : $"{note}. Short day — {string.Join("; ", shortNote)}.", days.Select(d => d.Day).ToList(), rows,
            $"Printed {DateTime.UtcNow:dd MMM yyyy}");
    }
}
