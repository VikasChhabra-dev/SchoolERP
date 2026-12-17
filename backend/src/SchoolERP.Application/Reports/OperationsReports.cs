using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Admissions;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

/// <summary>Teachers and staff with designation, joining date, contact and experience.</summary>
public sealed class StaffDirectoryReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("staff-directory", "Staff", "Staff directory",
        "Teachers and other staff with code, designation, qualification, joining date, years of service and contact details.",
        [new("type", "Staff", "choice", false, null, [new("Teacher", "Teachers"), new("Staff", "Other staff")]), new("status", "Status", "choice", false, "active", [new("active", "Working"), new("left", "Left"), new("all", "All")])],
        [P.EmployeesRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var type = args.Get("type");
        var status = args.Get("status") ?? "active";
        var list = new List<(string Kind, string Code, string Name, Gender Gender, string? Designation, string? Extra, string? Qualification, DateOnly Joined, DateOnly? Left, string Mobile, string? Email, bool Active)>();
        if (type != "Staff")
            list.AddRange((await db.Teachers.AsNoTracking().Select(e => new { e.EmployeeCode, e.FullName, e.Gender, e.Designation, e.Specialization, e.Qualification, e.JoiningDate, e.RelievingDate, e.Mobile, e.Email, e.IsActive }).ToListAsync(ct))
                .Select(e => ("Teacher", e.EmployeeCode, e.FullName, e.Gender, e.Designation, e.Specialization, e.Qualification, e.JoiningDate, e.RelievingDate, e.Mobile, e.Email, e.IsActive)));
        if (type != "Teacher")
            list.AddRange((await db.Staff.AsNoTracking().Select(e => new { e.EmployeeCode, e.FullName, e.Gender, e.Designation, e.Department, e.Qualification, e.JoiningDate, e.RelievingDate, e.Mobile, e.Email, e.IsActive }).ToListAsync(ct))
                .Select(e => ("Staff", e.EmployeeCode, e.FullName, e.Gender, e.Designation, e.Department, e.Qualification, e.JoiningDate, e.RelievingDate, e.Mobile, e.Email, e.IsActive)));
        if (status == "active") list = list.Where(e => e.Active).ToList();
        else if (status == "left") list = list.Where(e => !e.Active).ToList();
        var t = new ReportTable().Text("code", "Code").Text("name", "Name").Text("kind", "Teacher / staff").Text("designation", "Designation").Text("extra", "Subject / department")
            .Text("qualification", "Qualification").Date("joined", "Joined").Number("years", "Years").Text("mobile", "Mobile").Text("email", "Email").Text("status", "Status");
        foreach (var e in list.OrderBy(e => e.Kind).ThenBy(e => e.Name))
            t.Add(e.Code, e.Name, e.Kind, e.Designation, e.Extra, e.Qualification, e.Joined, Math.Round((((e.Left ?? today).DayNumber - e.Joined.DayNumber) / 365.25m), 1),
                e.Mobile, e.Email, e.Active ? "Working" : $"Left {e.Left:dd MMM yyyy}");
        t.Kpi("Teachers", list.Count(e => e.Kind == "Teacher").ToString()); t.Kpi("Other staff", list.Count(e => e.Kind == "Staff").ToString());
        t.Kpi("Women · men", $"{list.Count(e => e.Gender == Gender.Female)} · {list.Count(e => e.Gender == Gender.Male)}");
        return t.Build(Definition, status == "active" ? "Working now" : status == "left" ? "Former staff" : "All staff", clock, showTotals: false);
    }
}

/// <summary>Library use by class: loans, readers and overdue books in a period.</summary>
public sealed class LibraryUsageReport(IAppDbContext db, AttendanceCalendar calendar, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("library-usage", "Library & transport", "Library use by class",
        "Books borrowed per class in a period, how many students borrowed at least once, books overdue now and fines charged.",
        [ReportContext.From(), ReportContext.To()], [P.LibraryManage]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(new ReportArgs(new Dictionary<string, string?>()), ct);
        var today = await calendar.TodayAsync(ct);
        var (from, to) = args.Range(session.StartDate, today);
        var roster = await db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .Select(e => new { e.StudentId, Class = e.Section.Class.Name, e.Section.Class.DisplayOrder }).ToListAsync(ct);
        var classOf = roster.ToDictionary(r => r.StudentId, r => r.Class);
        var loans = await db.BookIssues.AsNoTracking().Where(i => i.StudentId != null && i.IssuedOn >= from && i.IssuedOn <= to)
            .Select(i => new { StudentId = i.StudentId!.Value, i.Status, i.DueOn, Fine = i.Return == null ? 0 : i.Return.FineAmount }).ToListAsync(ct);
        var overdueNow = await db.BookIssues.AsNoTracking().Where(i => i.StudentId != null && i.Return == null && i.DueOn < today).Select(i => i.StudentId!.Value).ToListAsync(ct);
        var staffLoans = await db.BookIssues.AsNoTracking().CountAsync(i => i.EmployeeId != null && i.IssuedOn >= from && i.IssuedOn <= to, ct);
        var t = new ReportTable().Text("class", "Class").Number("students", "Students", true).Number("loans", "Books borrowed", true).Number("readers", "Students who borrowed", true)
            .Percent("reach", "Reading reach").Number("perStudent", "Books per student").Number("overdue", "Overdue now", true).Money("fines", "Fines charged");
        foreach (var c in roster.GroupBy(r => new { r.Class, r.DisplayOrder }).OrderBy(g => g.Key.DisplayOrder))
        {
            var ids = c.Select(x => x.StudentId).ToHashSet();
            var mine = loans.Where(l => ids.Contains(l.StudentId)).ToList();
            var readers = mine.Select(l => l.StudentId).Distinct().Count();
            t.Add(c.Key.Class, ids.Count, mine.Count, readers, R.Pct(readers, ids.Count), ids.Count == 0 ? 0 : Math.Round((decimal)mine.Count / ids.Count, 1),
                overdueNow.Count(ids.Contains), mine.Sum(l => l.Fine));
        }
        var readersAll = loans.Where(l => classOf.ContainsKey(l.StudentId)).Select(l => l.StudentId).Distinct().Count();
        t.Kpi("Books borrowed", R.Num(loans.Count), $"+{staffLoans} by staff"); t.Kpi("Reading reach", $"{R.Pct(readersAll, roster.Count) ?? 0}%", "students who borrowed at least once");
        t.Kpi("Overdue now", overdueNow.Count.ToString());
        return t.Build(Definition, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}", clock, new ReportChart("bar", "class", ["loans"], "Books borrowed by class"),
            new Dictionary<string, object?> { ["reach"] = R.Pct(readersAll, roster.Count), ["perStudent"] = null });
    }
}

/// <summary>Riders, seats and monthly fee per route.</summary>
public sealed class RouteStrengthReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("transport-routes", "Library & transport", "Route strength",
        "Each route's vehicle, seats, students using it today (morning and afternoon), seat use, stops and the monthly transport fee of its riders.",
        [new("date", "On date", "date")], [P.TransportManage, P.TransportRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var on = args.Date("date") ?? await calendar.TodayAsync(ct);
        var routes = await db.TransportRoutes.AsNoTracking().Where(r => r.IsActive)
            .Select(r => new { r.Id, r.Name, r.Code, Vehicle = r.Vehicle == null ? null : r.Vehicle.RegistrationNumber, Seats = r.Vehicle == null ? 0 : r.Vehicle.Capacity, Driver = r.Driver == null ? null : r.Driver.FullName,
                Stops = r.Stops.Count(s => s.IsActive) }).ToListAsync(ct);
        var riders = await db.StudentTransportMappings.AsNoTracking().Where(m => m.FromDate <= on && (m.ToDate == null || m.ToDate >= on) && m.Student.Status == StudentStatus.Active)
            .Select(m => new { m.TransportStop.TransportRouteId, m.Direction, m.TransportStop.MonthlyFee }).ToListAsync(ct);
        var t = new ReportTable().Text("route", "Route").Text("vehicle", "Vehicle").Text("driver", "Driver").Number("seats", "Seats", true).Number("stops", "Stops", true)
            .Number("morning", "Morning riders", true).Number("afternoon", "Afternoon riders", true).Percent("use", "Seats used").Money("fee", "Monthly fee");
        foreach (var r in routes.OrderBy(r => r.Code ?? r.Name))
        {
            var mine = riders.Where(x => x.TransportRouteId == r.Id).ToList();
            int am = mine.Count(x => x.Direction != TransportDirection.Drop), pm = mine.Count(x => x.Direction != TransportDirection.Pickup);
            t.Add(r.Code is null ? r.Name : $"{r.Code} · {r.Name}", r.Vehicle, r.Driver, r.Seats, r.Stops, am, pm, R.Pct(Math.Max(am, pm), r.Seats), mine.Sum(x => x.MonthlyFee));
        }
        t.Kpi("Students on transport", riders.Count.ToString()); t.Kpi("Routes", routes.Count.ToString()); t.Kpi("Monthly transport fee", R.Inr(riders.Sum(r => r.MonthlyFee)));
        return t.Build(Definition, $"On {on:dd MMM yyyy}", clock, new ReportChart("bar", "route", ["morning", "seats"], "Riders and seats by route"),
            new Dictionary<string, object?> { ["use"] = null, ["vehicle"] = null, ["driver"] = null });
    }
}

/// <summary>Admission funnel by class for a session.</summary>
public sealed class AdmissionFunnelReport(IAppDbContext db, AdmissionSettingsService settings, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("admissions-funnel", "Admissions", "Admission funnel",
        "Applications per class for a session: received, under review, offered, waitlisted, enrolled, not accepted and withdrawn, with seats left and conversion.",
        [ReportContext.SessionFilter], [P.AdmissionsManage]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = args.Guid("sessionId") is null ? await settings.TargetSessionAsync(ct) : await ctx.SessionAsync(args, ct);
        var rules = (await settings.GetAsync(ct)).Classes;
        var apps = await db.AdmissionApplications.AsNoTracking().Where(a => a.AcademicSessionId == session.Id)
            .Select(a => new { a.ClassId, a.Status, a.Source, Fee = a.ApplicationFeePaymentId != null }).ToListAsync(ct);
        var classes = await db.Classes.AsNoTracking().OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var t = new ReportTable().Text("class", "Class").Number("seats", "Seats", true).Number("applied", "Applied", true).Number("review", "To decide", true)
            .Number("offered", "Offered", true).Number("waitlisted", "Waitlisted", true).Number("enrolled", "Enrolled", true).Number("rejected", "Not accepted", true)
            .Number("withdrawn", "Withdrawn", true).Number("left", "Seats left", true).Percent("conversion", "Enrolled of applied");
        foreach (var c in classes)
        {
            var mine = apps.Where(a => a.ClassId == c.Id).ToList();
            var rule = rules.FirstOrDefault(r => r.ClassId == c.Id);
            if (mine.Count == 0 && rule is not { Open: true }) continue;
            int N(params AdmissionStatus[] s) => mine.Count(a => s.Contains(a.Status));
            t.Add(c.Name, rule?.Seats, mine.Count, N(AdmissionStatus.Submitted, AdmissionStatus.UnderReview), N(AdmissionStatus.Approved), N(AdmissionStatus.Waitlisted),
                N(AdmissionStatus.Enrolled), N(AdmissionStatus.Rejected), N(AdmissionStatus.Withdrawn),
                AdmissionMath.SeatsLeft(rule?.Seats, N(AdmissionStatus.Approved), N(AdmissionStatus.Enrolled)), R.Pct(N(AdmissionStatus.Enrolled), mine.Count));
        }
        t.Kpi("Applications", apps.Count.ToString(), $"{apps.Count(a => a.Source == "online")} online"); t.Kpi("Enrolled", apps.Count(a => a.Status == AdmissionStatus.Enrolled).ToString());
        t.Kpi("Fee paid", apps.Count(a => a.Fee).ToString());
        return t.Build(Definition, $"Session {session.Name}", clock, new ReportChart("stacked", "class", ["review", "offered", "waitlisted", "enrolled"], "Applications by stage"),
            new Dictionary<string, object?> { ["conversion"] = R.Pct(apps.Count(a => a.Status == AdmissionStatus.Enrolled), apps.Count) });
    }
}

/// <summary>Messages sent per channel and how many were delivered.</summary>
public sealed class MessageDeliveryReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("message-delivery", "Communication", "Message delivery",
        "Notices sent by app, SMS, email and WhatsApp in a period: sent, delivered, failed and skipped, by notice category. SMS counts help check the provider's bill.",
        [ReportContext.From(), ReportContext.To()], [P.AnnouncementsManage, P.SchoolManage]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var (from, to) = args.Range(new DateOnly(today.Year, today.Month, 1), today);
        var tz = await calendar.TimeZoneAsync(ct);
        var uf = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
        var ut = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        var rows = await db.NotificationLogs.AsNoTracking().Where(l => l.CreatedAt >= uf && l.CreatedAt < ut)
            .GroupBy(l => new { l.Channel, l.Status, l.Notification.Type }).Select(g => new { g.Key.Channel, g.Key.Status, g.Key.Type, N = g.Count() }).ToListAsync(ct);
        var t = new ReportTable().Text("category", "Category").Text("channel", "Channel").Number("total", "Messages", true).Number("delivered", "Sent / delivered", true)
            .Number("failed", "Failed", true).Number("skipped", "Skipped", true).Number("waiting", "Waiting", true).Percent("rate", "Delivered");
        var grouped = rows.GroupBy(r => new { Category = Communication.NotificationRouting.Category(r.Type), r.Channel }).OrderBy(g => g.Key.Category).ThenBy(g => g.Key.Channel);
        foreach (var g in grouped)
        {
            int N(params DeliveryStatus[] s) => g.Where(x => s.Contains(x.Status)).Sum(x => x.N);
            int total = g.Sum(x => x.N), ok = N(DeliveryStatus.Sent, DeliveryStatus.Delivered, DeliveryStatus.Read);
            t.Add(char.ToUpper(g.Key.Category[0]) + g.Key.Category[1..], g.Key.Channel == NotificationChannel.Sms ? "SMS" : g.Key.Channel.ToString(), total, ok, N(DeliveryStatus.Failed),
                N(DeliveryStatus.Skipped), N(DeliveryStatus.Queued), R.Pct(ok, total - N(DeliveryStatus.Skipped)));
        }
        foreach (var ch in rows.Select(r => r.Channel).Distinct().OrderBy(c => c))
            t.Kpi(ch == NotificationChannel.Sms ? "SMS" : ch.ToString(), R.Num(rows.Where(r => r.Channel == ch && r.Status is DeliveryStatus.Sent or DeliveryStatus.Delivered or DeliveryStatus.Read).Sum(r => r.N)), "sent");
        t.Note("Skipped: nothing to send to (no app installed, no mobile number or email) or the daily SMS limit was reached.");
        return t.Build(Definition, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}", clock, totals: new Dictionary<string, object?> { ["channel"] = null, ["rate"] = null });
    }
}
