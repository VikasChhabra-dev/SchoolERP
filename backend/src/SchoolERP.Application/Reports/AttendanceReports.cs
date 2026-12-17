using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

/// <summary>Attendance by section over a period: days marked, average attendance, absences and students below the threshold.</summary>
public sealed class AttendanceSummaryReport(IAppDbContext db, AttendanceCalendar calendar, AttendanceSettingsService settings, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("attendance-sections", "Attendance", "Attendance by section",
        "Average daily attendance per section for a period, days marked, absences and how many students are below the threshold.",
        [ReportContext.From(), ReportContext.To(), ReportContext.ClassFilter(), new("threshold", "Threshold %", "number")], [P.AttendanceRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(new ReportArgs(new Dictionary<string, string?>()), ct);
        var s = await settings.GetAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var (from, to) = args.Range(session.StartDate, today < session.EndDate ? today : session.EndDate);
        var limit = args.Decimal("threshold") ?? s.LowAttendanceThreshold;
        var sections = db.Sections.AsNoTracking().Where(x => x.AcademicSessionId == session.Id);
        if (args.Guid("classId") is { } cid) sections = sections.Where(x => x.ClassId == cid);
        var list = await sections.Select(x => new { x.Id, Class = x.Class.Name, x.Class.DisplayOrder, x.Name }).ToListAsync(ct);
        var ids = list.Select(x => x.Id).ToList();
        var marks = await db.StudentAttendance.AsNoTracking().Where(a => ids.Contains(a.SectionId) && a.PeriodNumber == 0 && a.Date >= from && a.Date <= to)
            .Select(a => new { a.SectionId, a.StudentId, a.Status }).ToListAsync(ct);
        var days = await db.AttendanceRegisters.AsNoTracking().Where(r => ids.Contains(r.SectionId) && r.PeriodNumber == 0 && r.Date >= from && r.Date <= to)
            .GroupBy(r => r.SectionId).Select(g => new { g.Key, N = g.Select(r => r.Date).Distinct().Count() }).ToListAsync(ct);
        var cal = await calendar.RangeAsync(from, to, ct);
        var working = cal.WorkingDays(to < today ? to : today);

        var t = new ReportTable().Text("class", "Section").Number("students", "Students", true).Number("days", "Days marked").Percent("attendance", "Attendance")
            .Number("absent", "Absences", true).Number("late", "Late arrivals", true).Number("below", $"Below {limit:0.#}%", true);
        decimal attendedAll = 0, markedAll = 0;
        var unmarked = 0;
        foreach (var sec in list.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Name))
        {
            var mine = marks.Where(m => m.SectionId == sec.Id).GroupBy(m => m.StudentId).Select(g => AttendanceMath.Count(g.Select(x => x.Status), s.CountLeaveAsPresent)).ToList();
            if (mine.Count == 0) { unmarked++; continue; }
            var marked = mine.Sum(c => c.Marked);
            var attended = mine.Sum(c => (c.Percentage ?? 0) * c.Marked / 100m);
            attendedAll += attended; markedAll += marked;
            t.Add($"{sec.Class} {sec.Name}", mine.Count, days.FirstOrDefault(d => d.Key == sec.Id)?.N ?? 0, R.Pct(attended, marked),
                mine.Sum(c => c.Absent), mine.Sum(c => c.Late), mine.Count(c => c.Percentage is { } p && p < limit));
        }
        t.Kpi("Average attendance", $"{R.Pct(attendedAll, markedAll) ?? 0}%");
        t.Kpi("School days", working.ToString(), $"{from:dd MMM} – {to:dd MMM yyyy}");
        t.Kpi("Students below threshold", R.Num(marks.GroupBy(m => m.StudentId).Count(g => AttendanceMath.Count(g.Select(x => x.Status), s.CountLeaveAsPresent).Percentage is { } p && p < limit)));
        if (unmarked > 0) t.Note($"{unmarked} section{(unmarked == 1 ? "" : "s")} with no attendance marked in the period {(unmarked == 1 ? "is" : "are")} not shown.");
        t.Note($"Attendance counts present and late days, half days as half{(s.CountLeaveAsPresent ? " and approved leave" : "")}, over the days each student was marked.");
        return t.Build(Definition, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}", clock, new ReportChart("bar", "class", ["attendance"], "Attendance % by section"),
            new Dictionary<string, object?> { ["attendance"] = R.Pct(attendedAll, markedAll) });
    }
}

/// <summary>Month by month attendance for the session (whole school or one class).</summary>
public sealed class AttendanceTrendReport(IAppDbContext db, AttendanceCalendar calendar, AttendanceSettingsService settings, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("attendance-trend", "Attendance", "Attendance trend",
        "Average student attendance and staff attendance for each month of the session.", [ReportContext.SessionFilter, ReportContext.ClassFilter()], [P.AttendanceRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var s = await settings.GetAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var end = today < session.EndDate ? today : session.EndDate;
        var q = db.StudentAttendance.AsNoTracking().Where(a => a.AcademicSessionId == session.Id && a.PeriodNumber == 0 && a.Date <= end);
        if (args.Guid("classId") is { } cid) q = q.Where(a => db.Sections.Any(x => x.Id == a.SectionId && x.ClassId == cid));
        var stats = await q.GroupBy(a => new { a.Date.Year, a.Date.Month, a.Status }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        var staff = await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date >= session.StartDate && a.Date <= end)
            .GroupBy(a => new { a.Date.Year, a.Date.Month, a.Status }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        var t = new ReportTable().Text("month", "Month").Number("days", "School days").Number("marked", "Student-days marked", true).Percent("students", "Students")
            .Number("absent", "Absences", true).Percent("staff", "Staff");
        decimal att = 0, mk = 0;
        for (var m = new DateOnly(session.StartDate.Year, session.StartDate.Month, 1); m <= end; m = m.AddMonths(1))
        {
            var mine = stats.Where(x => x.Year == m.Year && x.Month == m.Month).SelectMany(x => Enumerable.Repeat(x.Status, x.N));
            var c = AttendanceMath.Count(mine, s.CountLeaveAsPresent);
            var st = AttendanceMath.Count(staff.Where(x => x.Year == m.Year && x.Month == m.Month).SelectMany(x => Enumerable.Repeat(x.Status, x.N)), true);
            var monthEnd = m.AddMonths(1).AddDays(-1);
            var cal = await calendar.RangeAsync(m < session.StartDate ? session.StartDate : m, monthEnd > end ? end : monthEnd, ct);
            att += (c.Percentage ?? 0) * c.Marked / 100m; mk += c.Marked;
            t.Add(R.Month(m.Year, m.Month), cal.WorkingDays(monthEnd > end ? end : monthEnd), c.Marked, c.Percentage, c.Absent, st.Percentage);
        }
        t.Kpi("Session so far", $"{R.Pct(att, mk) ?? 0}%");
        return t.Build(Definition, $"Session {session.Name}", clock, new ReportChart("line", "month", ["students", "staff"], "Attendance % by month"),
            new Dictionary<string, object?> { ["students"] = R.Pct(att, mk) });
    }
}

/// <summary>Staff attendance and leave for a month, per employee.</summary>
public sealed class StaffAttendanceReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("staff-attendance", "Staff", "Staff attendance",
        "Each teacher's and staff member's days present, late, on leave and absent in a month.",
        [new("month", "Month", "month"), new("type", "Staff", "choice", false, null, [new("Teacher", "Teachers"), new("Staff", "Other staff")])], [P.EmployeesRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var (year, month) = args.Month("month") ?? (today.Year, today.Month);
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var upTo = to < today ? to : today;
        var type = args.Get("type");
        var people = new List<(Guid Id, EmployeeType Type, string Code, string Name, string Designation)>();
        if (type != "Staff")
            people.AddRange((await db.Teachers.AsNoTracking().Where(e => e.IsActive && e.JoiningDate <= to).Select(e => new { e.Id, e.EmployeeCode, e.FullName, e.Designation }).ToListAsync(ct))
                .Select(e => (e.Id, EmployeeType.Teacher, e.EmployeeCode, e.FullName, e.Designation ?? "Teacher")));
        if (type != "Teacher")
            people.AddRange((await db.Staff.AsNoTracking().Where(e => e.IsActive && e.JoiningDate <= to).Select(e => new { e.Id, e.EmployeeCode, e.FullName, e.Designation }).ToListAsync(ct))
                .Select(e => (e.Id, EmployeeType.Staff, e.EmployeeCode, e.FullName, e.Designation ?? "Staff")));
        var marks = await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date >= from && a.Date <= to).Select(a => new { a.EmployeeId, a.Status }).ToListAsync(ct);
        var working = (await calendar.RangeAsync(from, to, ct)).WorkingDays(upTo);
        var t = new ReportTable().Text("code", "Code").Text("name", "Name").Text("designation", "Designation").Number("present", "Present", true).Number("late", "Late", true)
            .Number("half", "Half days", true).Number("leave", "Leave", true).Number("absent", "Absent", true).Number("unmarked", "Not marked", true).Percent("pct", "Attendance");
        decimal att = 0, mk = 0;
        foreach (var p in people.OrderBy(p => p.Type).ThenBy(p => p.Name))
        {
            var c = AttendanceMath.Count(marks.Where(m => m.EmployeeId == p.Id).Select(m => m.Status), true);
            att += (c.Percentage ?? 0) * c.Marked / 100m; mk += c.Marked;
            t.Add(p.Code, p.Name, p.Designation, c.Present, c.Late, c.HalfDay, c.Leave, c.Absent, Math.Max(0, working - c.Marked), c.Percentage);
        }
        t.Kpi("Working days", working.ToString()); t.Kpi("Staff", people.Count.ToString()); t.Kpi("Average attendance", $"{R.Pct(att, mk) ?? 0}%");
        t.Note("Approved leave counts as attended here; unpaid leave and absences reduce pay in payroll.");
        return t.Build(Definition, R.Month(year, month), clock, totals: new Dictionary<string, object?> { ["pct"] = R.Pct(att, mk), ["designation"] = null });
    }
}
