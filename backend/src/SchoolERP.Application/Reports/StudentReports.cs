using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

/// <summary>Students on the roll per section with capacity, gender split and vacancies.</summary>
public sealed class StudentStrengthReport(IAppDbContext db, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("students-strength", "Students", "Class strength",
        "Students on the roll in every section, boys and girls, capacity and seats free.", [ReportContext.SessionFilter], [P.StudentsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == session.Id)
            .Select(s => new { s.Id, Class = s.Class.Name, s.Class.DisplayOrder, s.Name, s.Capacity }).ToListAsync(ct);
        var counts = await db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .GroupBy(e => new { e.SectionId, e.Student.Gender }).Select(g => new { g.Key.SectionId, g.Key.Gender, N = g.Count() }).ToListAsync(ct);
        int N(Guid s, Gender g) => counts.FirstOrDefault(c => c.SectionId == s && c.Gender == g)?.N ?? 0;
        var t = new ReportTable().Text("class", "Class").Text("section", "Section").Number("capacity", "Capacity", true).Number("boys", "Boys", true)
            .Number("girls", "Girls", true).Number("other", "Other", true).Number("total", "Total", true).Number("vacant", "Seats free", true).Percent("fill", "Filled");
        foreach (var s in sections.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name))
        {
            var total = counts.Where(c => c.SectionId == s.Id).Sum(c => c.N);
            t.Add(s.Class, s.Name, s.Capacity, N(s.Id, Gender.Male), N(s.Id, Gender.Female), N(s.Id, Gender.Other), total, Math.Max(0, s.Capacity - total), R.Pct(total, s.Capacity));
        }
        int all = counts.Sum(c => c.N), cap = sections.Sum(s => s.Capacity);
        t.Kpi("Students", R.Num(all)); t.Kpi("Boys · girls", $"{counts.Where(c => c.Gender == Gender.Male).Sum(c => c.N)} · {counts.Where(c => c.Gender == Gender.Female).Sum(c => c.N)}");
        t.Kpi("Sections", sections.Count.ToString()); t.Kpi("Seats filled", $"{R.Pct(all, cap) ?? 0}%", $"{cap - all} free");
        return t.Build(Definition, $"Session {session.Name}", clock, new ReportChart("stacked", "class", ["boys", "girls"], "Students by section"),
            new Dictionary<string, object?> { ["fill"] = R.Pct(all, cap), ["section"] = null });
    }
}

/// <summary>Admissions and leavers between two dates.</summary>
public sealed class StudentMovementReport(IAppDbContext db, AttendanceCalendar calendar, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("students-movement", "Students", "Admissions and leavers",
        "Students admitted and students who left (transfer, withdrawal, graduation) in a period, with reasons.",
        [ReportContext.From(), ReportContext.To(), new("kind", "Show", "choice", false, "all", [new("all", "Both"), new("in", "Admissions"), new("out", "Leavers")])], [P.StudentsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(new ReportArgs(new Dictionary<string, string?>()), ct);
        var today = await calendar.TodayAsync(ct);
        var (from, to) = args.Range(session.StartDate, today < session.EndDate ? today : session.EndDate);
        var kind = args.Get("kind") ?? "all";
        var t = new ReportTable().Date("date", "Date").Text("movement", "Movement").Text("admission", "Adm. no.").Text("name", "Student").Text("class", "Class")
            .Text("detail", "Reason / previous or next school").Text("tc", "TC no.");
        var rows = new List<(DateOnly Date, object?[] Row)>();
        if (kind != "out")
        {
            var ins = await db.Students.AsNoTracking().Where(s => s.AdmissionDate >= from && s.AdmissionDate <= to)
                .Select(s => new { s.AdmissionDate, s.AdmissionNumber, s.FirstName, s.LastName, s.PreviousSchool,
                    Class = s.Enrollments.OrderBy(e => e.EnrolledOn).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault() }).ToListAsync(ct);
            rows.AddRange(ins.Select(s => (s.AdmissionDate, new object?[] { s.AdmissionDate, "Admitted", s.AdmissionNumber, R.Name(s.FirstName, s.LastName), s.Class, s.PreviousSchool, null })));
        }
        if (kind != "in")
        {
            var outs = await db.Students.AsNoTracking().Where(s => s.WithdrawnOn != null && s.WithdrawnOn >= from && s.WithdrawnOn <= to && s.Status != StudentStatus.Active)
                .Select(s => new { s.WithdrawnOn, s.Status, s.AdmissionNumber, s.FirstName, s.LastName, s.WithdrawalReason, s.TransferredToSchool, s.TransferCertificateNumber,
                    Class = s.Enrollments.OrderByDescending(e => e.EnrolledOn).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault() }).ToListAsync(ct);
            rows.AddRange(outs.Select(s => (s.WithdrawnOn!.Value, new object?[] { s.WithdrawnOn, s.Status switch { StudentStatus.Transferred => "Transferred", StudentStatus.Alumni => "Graduated", _ => "Withdrawn" },
                s.AdmissionNumber, R.Name(s.FirstName, s.LastName), s.Class, string.Join(" · ", new[] { s.WithdrawalReason, s.TransferredToSchool }.Where(x => !string.IsNullOrWhiteSpace(x))), s.TransferCertificateNumber })));
        }
        foreach (var r in rows.OrderBy(r => r.Date)) t.Add(r.Row);
        var inCount = rows.Count(r => (string)r.Row[1]! == "Admitted");
        t.Kpi("Admitted", inCount.ToString()); t.Kpi("Left", (rows.Count - inCount).ToString()); t.Kpi("Net change", (inCount - (rows.Count - inCount)).ToString("+0;-0;0"));
        return t.Build(Definition, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}", clock, showTotals: false);
    }
}

/// <summary>A printable student list with contacts, by class or section.</summary>
public sealed class StudentDirectoryReport(IAppDbContext db, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("students-directory", "Students", "Student directory",
        "Students with roll number, date of birth, blood group and the main parent's contact. For class lists, emergency contacts and ID cards.",
        [ReportContext.SessionFilter, ReportContext.ClassFilter(), ReportContext.SectionFilter, new("gender", "Gender", "choice", false, null, [new("Male", "Boys"), new("Female", "Girls")])], [P.StudentsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var q = db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active);
        if (args.Guid("sectionId") is { } sec) q = q.Where(e => e.SectionId == sec);
        else if (args.Guid("classId") is { } cls) q = q.Where(e => e.Section.ClassId == cls);
        if (args.Get("gender") is { } g && Enum.TryParse<Gender>(g, out var gender)) q = q.Where(e => e.Student.Gender == gender);
        var rows = await q.OrderBy(e => e.Section.Class.DisplayOrder).ThenBy(e => e.Section.Name).ThenBy(e => e.RollNumber == null).ThenBy(e => e.RollNumber).ThenBy(e => e.Student.FirstName)
            .Select(e => new
            {
                Class = e.Section.Class.Name, Section = e.Section.Name, e.RollNumber, e.Student.AdmissionNumber, e.Student.FirstName, e.Student.LastName, e.Student.Gender,
                e.Student.DateOfBirth, e.Student.BloodGroup, e.Student.Address,
                Parent = e.Student.Parents.OrderByDescending(p => p.IsPrimaryContact).Select(p => new { p.Parent.FullName, p.Relationship, p.Parent.Mobile }).FirstOrDefault()
            }).Take(ReportTable.MaxRows + 1).ToListAsync(ct);
        var t = new ReportTable().Text("class", "Class").Number("roll", "Roll").Text("admission", "Adm. no.").Text("name", "Student").Text("gender", "Gender")
            .Date("dob", "Date of birth").Text("blood", "Blood group").Text("parent", "Parent").Text("mobile", "Mobile").Text("address", "Address");
        foreach (var r in rows)
            t.Add($"{r.Class} {r.Section}", r.RollNumber, r.AdmissionNumber, R.Name(r.FirstName, r.LastName), r.Gender.ToString(), r.DateOfBirth, r.BloodGroup,
                r.Parent is null ? null : $"{r.Parent.FullName} ({r.Parent.Relationship})", r.Parent?.Mobile, r.Address);
        t.Kpi("Students", R.Num(Math.Min(rows.Count, ReportTable.MaxRows)));
        return t.Build(Definition, $"Session {session.Name}", clock, showTotals: false);
    }
}

/// <summary>Birthdays in a month (students on the roll and staff).</summary>
public sealed class BirthdayReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("birthdays", "Students", "Birthdays",
        "Students and staff with a birthday in the month, by day: for the assembly, the notice board and greetings.",
        [new("month", "Month", "month"), new("who", "Who", "choice", false, "all", [new("all", "Students and staff"), new("students", "Students"), new("staff", "Staff")])],
        [P.StudentsRead, P.EmployeesRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var (year, month) = args.Month("month") ?? (today.Year, today.Month);
        var who = args.Get("who") ?? "all";
        var list = new List<(int Day, string Name, string Kind, string Detail, int Turns)>();
        if (who != "staff")
        {
            var st = await db.StudentEnrollments.AsNoTracking().Where(e => e.IsCurrent && e.AcademicSession.IsCurrent && e.Student.Status == StudentStatus.Active && e.Student.DateOfBirth.Month == month)
                .Select(e => new { e.Student.FirstName, e.Student.LastName, e.Student.DateOfBirth, Class = e.Section.Class.Name + " " + e.Section.Name }).ToListAsync(ct);
            list.AddRange(st.Select(s => (s.DateOfBirth.Day, R.Name(s.FirstName, s.LastName), "Student", s.Class, year - s.DateOfBirth.Year)));
        }
        if (who != "students")
        {
            var t1 = await db.Teachers.AsNoTracking().Where(e => e.IsActive && e.DateOfBirth != null && e.DateOfBirth.Value.Month == month).Select(e => new { e.FullName, e.DateOfBirth, e.Designation }).ToListAsync(ct);
            var t2 = await db.Staff.AsNoTracking().Where(e => e.IsActive && e.DateOfBirth != null && e.DateOfBirth.Value.Month == month).Select(e => new { e.FullName, e.DateOfBirth, e.Designation }).ToListAsync(ct);
            list.AddRange(t1.Concat(t2).Select(e => (e.DateOfBirth!.Value.Day, e.FullName, "Staff", e.Designation ?? "Staff", year - e.DateOfBirth.Value.Year)));
        }
        var t = new ReportTable().Number("day", "Day").Text("name", "Name").Text("kind", "Student / staff").Text("detail", "Class / designation").Number("turns", "Turns");
        foreach (var b in list.OrderBy(b => b.Day).ThenBy(b => b.Kind).ThenBy(b => b.Name)) t.Add(b.Day, b.Name, b.Kind, b.Detail, b.Turns);
        t.Kpi("Birthdays", list.Count.ToString());
        if (year == today.Year && month == today.Month) t.Kpi("Today", list.Count(b => b.Day == today.Day).ToString());
        return t.Build(Definition, R.Month(year, month), clock, showTotals: false);
    }
}

/// <summary>Families with more than one child on the roll (for sibling concessions and PTMs).</summary>
public sealed class SiblingReport(IAppDbContext db, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("siblings", "Students", "Siblings",
        "Parents with two or more children studying in the school, with each child's class. Useful for sibling concessions and meeting schedules.", [], [P.StudentsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var rows = await db.ParentStudentMappings.AsNoTracking().Where(m => m.Student.Status == StudentStatus.Active)
            .Select(m => new
            {
                m.ParentId, m.Parent.FullName, m.Parent.Mobile, m.Relationship, m.Student.FirstName, m.Student.LastName, m.Student.AdmissionNumber,
                Class = m.Student.Enrollments.Where(e => e.IsCurrent && e.AcademicSession.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault(),
                Order = m.Student.Enrollments.Where(e => e.IsCurrent && e.AcademicSession.IsCurrent).Select(e => e.Section.Class.DisplayOrder).FirstOrDefault()
            }).ToListAsync(ct);
        // One line per family: both parents of the same children count once (the main contact's record is shown).
        var families = rows.GroupBy(r => r.ParentId).Where(g => g.Count() > 1)
            .GroupBy(g => string.Join(",", g.Select(c => c.AdmissionNumber).OrderBy(x => x))).Select(x => x.First())
            .OrderBy(g => g.First().FullName).ToList();
        var t = new ReportTable().Text("parent", "Parent").Text("mobile", "Mobile").Number("children", "Children", true).Text("list", "Children (class, adm. no.)");
        foreach (var f in families)
            t.Add($"{f.First().FullName} ({f.First().Relationship})", f.First().Mobile, f.Count(),
                string.Join("; ", f.OrderBy(c => c.Order).Select(c => $"{R.Name(c.FirstName, c.LastName)} ({c.Class ?? "—"}, {c.AdmissionNumber})")));
        t.Kpi("Families", families.Count.ToString()); t.Kpi("Children", families.Sum(f => f.Count()).ToString());
        return t.Build(Definition, "Students on the roll", clock);
    }
}
