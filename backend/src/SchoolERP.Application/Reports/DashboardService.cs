using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

public sealed record DashboardKpi(string Section, string Label, string Value, string? Hint = null, string? Href = null, string? Tone = null);
public sealed record DashboardLine(string Name, IReadOnlyList<decimal?> Values);
public sealed record DashboardChart(string Key, string Title, string Kind, IReadOnlyList<string> Labels, IReadOnlyList<DashboardLine> Lines, string? Unit = null, string? Href = null);
public sealed record DashboardAlert(string Tone, string Text, string? Href);
public sealed record DashboardEvent(DateOnly Date, string Title, string Kind);

public sealed record Dashboard(string SchoolName, string? SessionName, DateOnly Today, IReadOnlyList<string> Sections, IReadOnlyList<DashboardKpi> Kpis,
    IReadOnlyList<DashboardChart> Charts, IReadOnlyList<DashboardAlert> Alerts, IReadOnlyList<DashboardEvent> Upcoming, IReadOnlyList<string> BirthdaysToday);

/// <summary>
/// The office dashboard: live numbers from every module the caller can see (students, attendance, staff, fees, exams, admissions, library,
/// transport), trends, things needing attention and the next two weeks. Each section appears only with its module's permission.
/// </summary>
public sealed class DashboardService(IAppDbContext db, ICurrentUser caller, AttendanceCalendar calendar, AttendanceSettingsService attendanceSettings, ResultService results)
{
    private bool Can(params string[] any) => any.Any(caller.HasPermission);

    public async Task<Dashboard> GetAsync(CancellationToken ct)
    {
        var school = await db.Schools.AsNoTracking().Select(s => s.Name).FirstAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var today = await calendar.TodayAsync(ct);
        var now = await calendar.LocalNowAsync(ct);
        var kpis = new List<DashboardKpi>();
        var charts = new List<DashboardChart>();
        var alerts = new List<DashboardAlert>();
        var sections = new List<string>();
        var tz = await calendar.TimeZoneAsync(ct);

        if (session is not null && Can(P.StudentsRead))
        {
            sections.Add("students");
            var roll = await db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active)
                .Select(e => new { e.Student.Gender, Class = e.Section.Class.Name, e.Section.Class.DisplayOrder, e.Student.AdmissionDate }).ToListAsync(ct);
            var left = await db.Students.AsNoTracking().CountAsync(s => s.WithdrawnOn >= session.StartDate && s.Status != StudentStatus.Active, ct);
            kpis.Add(new("students", "Students", roll.Count.ToString("#,##0"), $"{roll.Count(r => r.Gender == Gender.Male)} boys · {roll.Count(r => r.Gender == Gender.Female)} girls", "/reports/students-strength"));
            kpis.Add(new("students", "Joined this session", roll.Count(r => r.AdmissionDate >= session.StartDate).ToString(), $"{left} left", "/reports/students-movement"));
            var byClass = roll.GroupBy(r => new { r.Class, r.DisplayOrder }).OrderBy(g => g.Key.DisplayOrder).ToList();
            charts.Add(new("strength", "Students by class", "stacked", byClass.Select(g => g.Key.Class).ToList(),
                [new("Boys", byClass.Select(g => (decimal?)g.Count(x => x.Gender == Gender.Male)).ToList()), new("Girls", byClass.Select(g => (decimal?)g.Count(x => x.Gender == Gender.Female)).ToList())],
                null, "/reports/students-strength"));
            var bdays = await db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active
                    && e.Student.DateOfBirth.Month == today.Month && e.Student.DateOfBirth.Day == today.Day)
                .Select(e => e.Student.FirstName + " " + (e.Student.LastName ?? "") + " (" + e.Section.Class.Name + " " + e.Section.Name + ")").ToListAsync(ct);
            birthdays.AddRange(bdays.Select(b => b.Replace("  ", " ")));
        }

        if (session is not null && Can(P.AttendanceRead))
        {
            sections.Add("attendance");
            var settings = await attendanceSettings.GetAsync(ct);
            var cal = await calendar.RangeAsync(today.AddDays(-40), today, ct);
            var days = cal.Dates().Where(cal.IsWorkingDay).TakeLast(14).ToList();
            var first = days.FirstOrDefault();
            var marks = await db.StudentAttendance.AsNoTracking().Where(a => a.AcademicSessionId == session.Id && a.PeriodNumber == 0 && a.Date >= first && a.Date <= today)
                .GroupBy(a => new { a.Date, a.Status }).Select(g => new { g.Key.Date, g.Key.Status, N = g.Count() }).ToListAsync(ct);
            decimal? Pct(DateOnly d) => AttendanceMath.Count(marks.Where(m => m.Date == d).SelectMany(m => Enumerable.Repeat(m.Status, m.N)), settings.CountLeaveAsPresent).Percentage;
            var totalSections = await db.Sections.CountAsync(s => s.AcademicSessionId == session.Id, ct);
            if (cal.IsWorkingDay(today))
            {
                var marked = await db.AttendanceRegisters.Where(r => r.AcademicSessionId == session.Id && r.Date == today && r.PeriodNumber == 0).Select(r => r.SectionId).Distinct().CountAsync(ct);
                var absent = marks.Where(m => m.Date == today && m.Status == AttendanceStatus.Absent).Sum(m => m.N);
                kpis.Add(new("attendance", "Attendance today", Pct(today) is { } p ? $"{p}%" : "Not marked", $"{marked} of {totalSections} sections marked · {absent} absent", "/attendance/reports",
                    Pct(today) is { } p2 && p2 < settings.LowAttendanceThreshold ? "amber" : null));
                if (marked < totalSections && now.TimeOfDay > (settings.TeacherCutoffTime ?? new TimeOnly(11, 0)).ToTimeSpan())
                    alerts.Add(new("amber", $"{totalSections - marked} section{(totalSections - marked == 1 ? "" : "s")} haven't marked attendance today.", "/attendance/reports"));
            }
            else kpis.Add(new("attendance", "Attendance today", "School closed", cal.Kind(today) == "holiday" ? "Holiday" : "Weekly off", "/attendance/reports"));
            charts.Add(new("attendance", "Attendance, last 14 school days", "line", days.Select(d => d.ToString("dd MMM")).ToList(), [new("Students", days.Select(Pct).ToList())], "%", "/reports/attendance-trend"));

            // Students below the threshold this session.
            var session0 = await db.StudentAttendance.AsNoTracking().Where(a => a.AcademicSessionId == session.Id && a.PeriodNumber == 0)
                .Select(a => new { a.StudentId, a.Status }).ToListAsync(ct);
            var low = session0.GroupBy(a => a.StudentId).Count(g => AttendanceMath.Count(g.Select(x => x.Status), settings.CountLeaveAsPresent).Percentage is { } p && p < settings.LowAttendanceThreshold);
            if (low > 0) alerts.Add(new("red", $"{low} student{(low == 1 ? " is" : "s are")} below {settings.LowAttendanceThreshold:0.#}% attendance this session.", "/attendance/reports?tab=low"));
        }

        if (Can(P.EmployeesRead))
        {
            sections.Add("staff");
            var teachers = await db.Teachers.CountAsync(e => e.IsActive, ct);
            var staff = await db.Staff.CountAsync(e => e.IsActive, ct);
            var todayMarks = await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date == today).GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int N(AttendanceStatus s) => todayMarks.FirstOrDefault(x => x.Key == s)?.N ?? 0;
            kpis.Add(new("staff", "Staff in today", $"{N(AttendanceStatus.Present) + N(AttendanceStatus.Late) + N(AttendanceStatus.HalfDay)} of {teachers + staff}",
                $"{N(AttendanceStatus.Leave)} on leave · {N(AttendanceStatus.Absent)} absent", "/staff-attendance"));
        }

        if (Can(P.FinanceReports))
        {
            sections.Add("fees");
            var startToday = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), tz);
            var m0 = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);
            var since = TimeZoneInfo.ConvertTimeToUtc(m0.ToDateTime(TimeOnly.MinValue), tz);
            var pays = await db.FeePayments.AsNoTracking().Where(p => p.PaidAt >= since).Select(p => new { p.PaidAt, p.Amount }).ToListAsync(ct);
            var local = pays.Select(p => (Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(p.PaidAt, tz)), p.Amount)).ToList();
            var thisMonth = local.Where(p => p.Date.Year == today.Year && p.Date.Month == today.Month).Sum(p => p.Amount);
            kpis.Add(new("fees", "Fees received today", R.Inr(local.Where(p => p.Date == today).Sum(p => p.Amount)), $"{R.Inr(thisMonth)} this month", "/reports/fees-modes"));
            if (session is not null)
            {
                var due = await db.FeeDemands.AsNoTracking().Where(d => d.AcademicSessionId == session.Id && FeeQueries.Live.Contains(d.Status))
                    .Select(d => new { d.StudentId, d.DueDate, Net = d.GrossAmount - d.DiscountAmount + d.LateFeeAmount, d.PaidAmount }).ToListAsync(ct);
                var dueSoFar = due.Where(d => d.DueDate <= today).ToList();
                var overdue = dueSoFar.Sum(d => d.Net - d.PaidAmount);
                var defaulters = dueSoFar.Where(d => d.Net - d.PaidAmount > 0).Select(d => d.StudentId).Distinct().Count();
                kpis.Add(new("fees", "Collected of dues so far", $"{R.Pct(dueSoFar.Sum(d => d.PaidAmount), dueSoFar.Sum(d => d.Net)) ?? 0}%", $"{R.Inr(overdue)} overdue", "/reports/fees-monthly",
                    overdue > 0 ? "amber" : null));
                if (defaulters > 0) alerts.Add(new("amber", $"{defaulters} student{(defaulters == 1 ? " has" : "s have")} overdue fees ({R.Inr(overdue)}).", "/fees/reports?tab=defaulters"));
            }
            var months = Enumerable.Range(0, 6).Select(i => m0.AddMonths(i)).ToList();
            charts.Add(new("fees", "Fees received, last 6 months", "bar", months.Select(m => m.ToString("MMM yy")).ToList(),
                [new("Received", months.Select(m => (decimal?)local.Where(p => p.Date.Year == m.Year && p.Date.Month == m.Month).Sum(p => p.Amount)).ToList())], "₹", "/reports/fees-monthly"));
        }

        if (session is not null && Can(P.ExamsRead))
        {
            var exam = await db.Examinations.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.ResultStatus == ResultStatus.Published)
                .OrderByDescending(e => e.PublishedAt).Select(e => new { e.Id, e.Name }).FirstOrDefaultAsync(ct);
            if (exam is not null)
            {
                sections.Add("exams");
                var classIds = await db.ExaminationSubjects.Where(s => s.ExaminationId == exam.Id).Select(s => s.ClassId).Distinct().ToListAsync(ct);
                int all = 0, passed = 0; decimal sum = 0;
                foreach (var cid in classIds)
                {
                    try
                    {
                        var st = (await results.ResultSheetAsync(exam.Id, cid, ct)).Students.Where(ExamReportData.Entered).ToList();
                        all += st.Count; passed += st.Count(s => s.Passed); sum += st.Sum(s => s.Percentage);
                    }
                    catch (AppException) { /* classes the caller can't see */ }
                }
                if (all > 0) kpis.Add(new("exams", $"Results · {exam.Name}", $"{R.Pct(passed, all)}% passed", $"average {Math.Round(sum / all, 1)}%", $"/reports/exam-classes?examId={exam.Id}"));
            }
        }

        if (Can(P.AdmissionsManage))
        {
            sections.Add("admissions");
            var target = await db.AcademicSessions.AsNoTracking().Where(s => session == null || s.StartDate > session.StartDate).OrderBy(s => s.StartDate).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct) ?? session?.Id;
            var apps = await db.AdmissionApplications.AsNoTracking().Where(a => a.AcademicSessionId == target).GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int A(params AdmissionStatus[] s) => apps.Where(x => s.Contains(x.Key)).Sum(x => x.N);
            var due = await db.AdmissionEnquiries.CountAsync(e => (e.Status == "New" || e.Status == "Contacted") && e.NextFollowUpOn != null && e.NextFollowUpOn <= today, ct);
            kpis.Add(new("admissions", "Admission applications", apps.Sum(a => a.N).ToString(), $"{A(AdmissionStatus.Submitted, AdmissionStatus.UnderReview)} to decide · {A(AdmissionStatus.Enrolled)} enrolled", "/admissions"));
            if (due > 0) alerts.Add(new("blue", $"{due} admission enquir{(due == 1 ? "y needs" : "ies need")} a follow-up call.", "/admissions/enquiries?due=1"));
        }

        if (Can(P.LibraryManage))
        {
            sections.Add("library");
            var onLoan = await db.BookIssues.CountAsync(i => i.Return == null, ct);
            var overdue = await db.BookIssues.CountAsync(i => i.Return == null && i.DueOn < today, ct);
            kpis.Add(new("library", "Library books out", onLoan.ToString(), $"{overdue} overdue", "/library", overdue > 0 ? "amber" : null));
        }

        if (Can(P.TransportManage, P.TransportRead))
        {
            sections.Add("transport");
            var riders = await db.StudentTransportMappings.CountAsync(m => m.FromDate <= today && (m.ToDate == null || m.ToDate >= today) && m.Student.Status == StudentStatus.Active, ct);
            var limit = today.AddDays(30);
            var docs = await db.Vehicles.CountAsync(v => v.IsActive && (v.FitnessValidTill < limit || v.InsuranceValidTill < limit || v.PucValidTill < limit || v.PermitValidTill < limit), ct);
            kpis.Add(new("transport", "Students on transport", riders.ToString(), docs > 0 ? $"{docs} vehicle document{(docs == 1 ? "" : "s")} due" : "Vehicle papers in order", "/transport"));
            if (docs > 0 && Can(P.TransportManage)) alerts.Add(new("amber", $"{docs} vehicle{(docs == 1 ? " has" : "s have")} fitness, insurance, PUC or permit due within 30 days.", "/transport/fleet"));
        }

        // The next two weeks: holidays and events.
        var upcoming = new List<DashboardEvent>();
        var horizon = today.AddDays(14);
        upcoming.AddRange((await db.Holidays.AsNoTracking().Where(h => h.ToDate >= today && h.FromDate <= horizon).Select(h => new { h.FromDate, h.Name }).ToListAsync(ct))
            .Select(h => new DashboardEvent(h.FromDate < today ? today : h.FromDate, h.Name, "holiday")));
        var e0 = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), tz);
        var e1 = TimeZoneInfo.ConvertTimeToUtc(horizon.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        upcoming.AddRange((await db.Events.AsNoTracking().Where(e => e.StartsAt >= e0 && e.StartsAt < e1).Select(e => new { e.StartsAt, e.Title }).ToListAsync(ct))
            .Select(e => new DashboardEvent(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(e.StartsAt, tz)), e.Title, "event")));

        return new Dashboard(school, session?.Name, today, sections, kpis, charts, alerts, upcoming.OrderBy(u => u.Date).Take(8).ToList(), birthdays);
    }

    private readonly List<string> birthdays = [];

    /// <summary>A short plain-text summary for the weekly digest (system context: every section).</summary>
    public async Task<(string Title, string Body)> DigestAsync(CancellationToken ct)
    {
        var d = await GetAsync(ct);
        // Notices hold up to 500 characters: the key figures first, then what needs attention.
        var lines = d.Kpis.Select(k => $"{k.Label}: {k.Value}").ToList();
        lines.AddRange(d.Alerts.Select(a => a.Text));
        var body = string.Join("\n", lines);
        if (body.Length > 495) body = body[..494].TrimEnd() + "…";
        return ($"Weekly summary · {d.Today:dd MMM yyyy}", body);
    }
}
