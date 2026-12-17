using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

internal static class FeeQueries
{
    public static readonly DemandStatus[] Live = [DemandStatus.Unpaid, DemandStatus.PartiallyPaid, DemandStatus.Paid];
}

/// <summary>Month by month: fees falling due, money collected and what is still unpaid of each month's dues.</summary>
public sealed class FeeTrendReport(IAppDbContext db, AttendanceCalendar calendar, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("fees-monthly", "Fees & finance", "Fee collection by month",
        "For each month of the session: fees due that month, money received (all modes, after reversals and refunds) and how much of that month's dues is still unpaid.",
        [ReportContext.SessionFilter, ReportContext.ClassFilter()], [P.FinanceReports]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var tz = await calendar.TimeZoneAsync(ct);
        var demands = db.FeeDemands.AsNoTracking().Where(d => d.AcademicSessionId == session.Id && FeeQueries.Live.Contains(d.Status));
        var uf = TimeZoneInfo.ConvertTimeToUtc(session.StartDate.ToDateTime(TimeOnly.MinValue), tz);
        var ut = TimeZoneInfo.ConvertTimeToUtc(session.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        var payments = db.FeePayments.AsNoTracking().Where(p => p.PaidAt >= uf && p.PaidAt < ut);
        if (args.Guid("classId") is { } cid)
        {
            var students = db.StudentEnrollments.Where(e => e.AcademicSessionId == session.Id && e.Section.ClassId == cid).Select(e => e.StudentId);
            demands = demands.Where(d => students.Contains(d.StudentId));
            payments = payments.Where(p => students.Contains(p.StudentId));
        }
        var due = await demands.Select(d => new { d.DueDate, Net = d.GrossAmount - d.DiscountAmount + d.LateFeeAmount, d.PaidAmount }).ToListAsync(ct);
        var paid = await payments.Select(p => new { p.PaidAt, p.Amount }).ToListAsync(ct);
        var paidLocal = paid.Select(p => (Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(p.PaidAt, tz)), p.Amount)).ToList();
        var t = new ReportTable().Text("month", "Month").Money("due", "Due this month").Money("collected", "Collected").Money("unpaid", "Still unpaid of this month's dues")
            .Percent("rate", "Collected of due").Money("cumulative", "Collected to date", false);
        decimal cumulative = 0;
        var today = await calendar.TodayAsync(ct);
        for (var m = new DateOnly(session.StartDate.Year, session.StartDate.Month, 1); m <= session.EndDate; m = m.AddMonths(1))
        {
            var mine = due.Where(d => d.DueDate.Year == m.Year && d.DueDate.Month == m.Month).ToList();
            var dueAmt = mine.Sum(d => d.Net);
            var col = paidLocal.Where(p => p.Date.Year == m.Year && p.Date.Month == m.Month).Sum(p => p.Amount);
            cumulative += col;
            var unpaid = mine.Sum(d => d.Net - d.PaidAmount);
            t.Add(R.Month(m.Year, m.Month), dueAmt, col, unpaid, R.Pct(dueAmt - unpaid, dueAmt), m <= today ? cumulative : null);
        }
        var total = due.Sum(d => d.Net);
        var unpaidAll = due.Sum(d => d.Net - d.PaidAmount);
        var overdue = due.Where(d => d.DueDate < today).Sum(d => d.Net - d.PaidAmount);
        t.Kpi("Session dues", R.Inr(total)); t.Kpi("Collected", R.Inr(paidLocal.Sum(p => p.Amount)));
        t.Kpi("Unpaid", R.Inr(unpaidAll), $"{R.Inr(overdue)} overdue"); t.Kpi("Collection rate", $"{R.Pct(total - unpaidAll, total) ?? 0}%");
        t.Note("“Collected” is money received in the month, whatever installment it paid; “still unpaid” is today's balance of the dues falling in that month.");
        return t.Build(Definition, $"Session {session.Name}", clock, new ReportChart("bar", "month", ["due", "collected"], "Due and collected by month"),
            new Dictionary<string, object?> { ["rate"] = R.Pct(total - unpaidAll, total), ["cumulative"] = null });
    }
}

/// <summary>Money received by payment mode, day by day or month by month.</summary>
public sealed class FeeModeReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("fees-modes", "Fees & finance", "Collection by payment mode",
        "Fees received in cash, UPI, cheque, cards and online gateways, per day or per month, after reversals and refunds. Helps match the bank and cash book.",
        [ReportContext.From(), ReportContext.To(), new("group", "Group by", "choice", false, "day", [new("day", "Day"), new("month", "Month")])], [P.FinanceReports]);

    private static readonly (string Key, string Label, PaymentMode[] Modes)[] Groups =
    [
        ("cash", "Cash", [PaymentMode.Cash]), ("upi", "UPI", [PaymentMode.Upi]), ("cheque", "Cheque", [PaymentMode.Cheque]),
        ("bank", "Bank transfer", [PaymentMode.BankTransfer, PaymentMode.NetBanking]), ("card", "Card", [PaymentMode.CreditCard, PaymentMode.DebitCard]),
        ("online", "Online gateway", [PaymentMode.Razorpay, PaymentMode.Cashfree]),
    ];

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var (from, to) = args.Range(new DateOnly(today.Year, today.Month, 1), today);
        var byMonth = args.Get("group") == "month";
        var tz = await calendar.TimeZoneAsync(ct);
        var uf = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
        var ut = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        var rows = await db.FeePayments.AsNoTracking().Where(p => p.PaidAt >= uf && p.PaidAt < ut).Select(p => new { p.PaidAt, p.Mode, p.Amount, p.ReversalOfPaymentId }).ToListAsync(ct);
        var local = rows.Select(r => (Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(r.PaidAt, tz)), r.Mode, r.Amount, Receipt: r.ReversalOfPaymentId is null && r.Amount > 0)).ToList();
        var t = new ReportTable().Text("period", byMonth ? "Month" : "Date");
        foreach (var g in Groups) t.Money(g.Key, g.Label);
        t.Money("total", "Total").Number("receipts", "Payments", true);
        var keys = local.Select(l => byMonth ? new DateOnly(l.Date.Year, l.Date.Month, 1) : l.Date).Distinct().OrderBy(d => d).ToList();
        foreach (var k in keys)
        {
            var mine = local.Where(l => byMonth ? l.Date.Year == k.Year && l.Date.Month == k.Month : l.Date == k).ToList();
            var row = new List<object?> { byMonth ? R.Month(k.Year, k.Month) : k.ToString("dd MMM yyyy (ddd)") };
            row.AddRange(Groups.Select(g => (object?)mine.Where(m => g.Modes.Contains(m.Mode)).Sum(m => m.Amount)));
            row.Add(mine.Sum(m => m.Amount)); row.Add(mine.Count(m => m.Receipt));
            t.Add(row.ToArray());
        }
        var total = local.Sum(l => l.Amount);
        t.Kpi("Received", R.Inr(total));
        foreach (var g in Groups.Where(g => local.Any(l => g.Modes.Contains(l.Mode))))
            t.Kpi(g.Label, R.Inr(local.Where(l => g.Modes.Contains(l.Mode)).Sum(l => l.Amount)), $"{R.Pct(local.Where(l => g.Modes.Contains(l.Mode)).Sum(l => l.Amount), total) ?? 0}%");
        return t.Build(Definition, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}", clock, new ReportChart("stacked", "period", Groups.Select(g => g.Key).ToList(), "Collection by mode"));
    }
}

/// <summary>Per fee head: billed, concession, collected and outstanding.</summary>
public sealed class FeeHeadReport(IAppDbContext db, AttendanceCalendar calendar, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("fees-heads", "Fees & finance", "Fee heads",
        "Each fee head (tuition, transport, …): amount billed, concessions, late fees, collected and outstanding, with how much is overdue.",
        [ReportContext.SessionFilter, ReportContext.ClassFilter()], [P.FinanceReports]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var today = await calendar.TodayAsync(ct);
        var q = db.FeeDemands.AsNoTracking().Where(d => d.AcademicSessionId == session.Id && FeeQueries.Live.Contains(d.Status));
        if (args.Guid("classId") is { } cid)
            q = q.Where(d => db.StudentEnrollments.Any(e => e.StudentId == d.StudentId && e.AcademicSessionId == session.Id && e.Section.ClassId == cid));
        var rows = await q.GroupBy(d => new { d.FeeCategory.Name, d.FeeCategory.DisplayOrder })
            .Select(g => new
            {
                g.Key.Name, g.Key.DisplayOrder, Gross = g.Sum(d => d.GrossAmount), Discount = g.Sum(d => d.DiscountAmount), Late = g.Sum(d => d.LateFeeAmount), Paid = g.Sum(d => d.PaidAmount),
                Overdue = g.Where(d => d.DueDate < today).Sum(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount), Students = g.Select(d => d.StudentId).Distinct().Count()
            }).ToListAsync(ct);
        var t = new ReportTable().Text("head", "Fee head").Number("students", "Students").Money("gross", "Billed").Money("discount", "Concession").Money("late", "Late fee")
            .Money("net", "Net due").Money("paid", "Collected").Money("outstanding", "Outstanding").Money("overdue", "Overdue").Percent("rate", "Collected");
        foreach (var r in rows.OrderBy(r => r.DisplayOrder))
        {
            var net = r.Gross - r.Discount + r.Late;
            t.Add(r.Name, r.Students, r.Gross, r.Discount, r.Late, net, r.Paid, net - r.Paid, r.Overdue, R.Pct(r.Paid, net));
        }
        decimal netAll = rows.Sum(r => r.Gross - r.Discount + r.Late), paidAll = rows.Sum(r => r.Paid);
        t.Kpi("Net due", R.Inr(netAll)); t.Kpi("Collected", R.Inr(paidAll)); t.Kpi("Concessions", R.Inr(rows.Sum(r => r.Discount)));
        return t.Build(Definition, $"Session {session.Name}", clock, new ReportChart("stacked", "head", ["paid", "outstanding"], "Collected and outstanding by head"),
            new Dictionary<string, object?> { ["rate"] = R.Pct(paidAll, netAll), ["students"] = null });
    }
}

/// <summary>The salary register of a month.</summary>
public sealed class SalaryRegisterReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("payroll-register", "Payroll", "Salary register",
        "Every employee's salary for a month: payable days, loss of pay, earnings, deductions, net pay and payment date.",
        [new("month", "Month", "month")], [P.SalaryManage]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var last = today.AddMonths(-1);
        var (year, month) = args.Month("month") ?? (last.Year, last.Month);
        var rows = await db.EmployeeSalaries.AsNoTracking().Where(s => s.Year == year && s.Month == month && !s.IsReversed && s.ReversalOfSalaryId == null)
            .OrderBy(s => s.EmployeeType).ThenBy(s => s.EmployeeName).ToListAsync(ct);
        var t = new ReportTable().Text("code", "Code").Text("name", "Employee").Text("designation", "Designation").Number("days", "Payable days").Number("lop", "LOP days", true)
            .Money("basic", "Basic").Money("allowances", "Allowances").Money("gross", "Gross earnings").Money("lopAmount", "LOP deducted").Money("deductions", "Deductions")
            .Money("net", "Net pay").Date("paid", "Paid on");
        foreach (var s in rows)
            t.Add(s.EmployeeCode, s.EmployeeName, s.Designation ?? s.EmployeeType.ToString(), s.PayableDays, s.LopDays, s.Basic, s.Allowances, s.GrossEarnings, s.LopAmount, s.Deductions, s.NetPay, s.PaidOn);
        t.Kpi("Employees", rows.Count.ToString()); t.Kpi("Net pay", R.Inr(rows.Sum(r => r.NetPay))); t.Kpi("Paid", $"{rows.Count(r => r.PaidOn != null)} of {rows.Count}");
        if (rows.Count == 0) t.Note("Payroll for this month hasn't been finalized yet.");
        return t.Build(Definition, R.Month(year, month), clock, totals: new Dictionary<string, object?> { ["days"] = null, ["designation"] = null });
    }
}

/// <summary>Salary cost per month for a financial year (April–March).</summary>
public sealed class PayrollCostReport(IAppDbContext db, AttendanceCalendar calendar, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("payroll-cost", "Payroll", "Salary cost by month",
        "Headcount, gross earnings, deductions and net pay for each month of a financial year (April to March).",
        [new("year", "Financial year starting", "year")], [P.SalaryManage]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var start = args.Int("year") ?? (today.Month >= 4 ? today.Year : today.Year - 1);
        if (start is < 2000 or > 2100) throw new BusinessRuleException("Choose a valid year.");
        var rows = await db.EmployeeSalaries.AsNoTracking().Where(s => !s.IsReversed && s.ReversalOfSalaryId == null && ((s.Year == start && s.Month >= 4) || (s.Year == start + 1 && s.Month <= 3)))
            .GroupBy(s => new { s.Year, s.Month, s.EmployeeType }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.EmployeeType, N = g.Count(), Gross = g.Sum(s => s.GrossEarnings), Ded = g.Sum(s => s.Deductions + s.LopAmount), Net = g.Sum(s => s.NetPay) })
            .ToListAsync(ct);
        var t = new ReportTable().Text("month", "Month").Number("teachers", "Teachers").Number("staff", "Other staff").Money("gross", "Gross earnings").Money("deductions", "Deductions incl. LOP")
            .Money("net", "Net pay").Money("teacherNet", "Teachers' net").Money("staffNet", "Staff net");
        for (var m = new DateOnly(start, 4, 1); m < new DateOnly(start + 1, 4, 1); m = m.AddMonths(1))
        {
            var mine = rows.Where(r => r.Year == m.Year && r.Month == m.Month).ToList();
            if (mine.Count == 0 && m > today) continue;
            t.Add(R.Month(m.Year, m.Month), mine.Where(r => r.EmployeeType == EmployeeType.Teacher).Sum(r => r.N), mine.Where(r => r.EmployeeType == EmployeeType.Staff).Sum(r => r.N),
                mine.Sum(r => r.Gross), mine.Sum(r => r.Ded), mine.Sum(r => r.Net), mine.Where(r => r.EmployeeType == EmployeeType.Teacher).Sum(r => r.Net), mine.Where(r => r.EmployeeType == EmployeeType.Staff).Sum(r => r.Net));
        }
        t.Kpi("Net pay this year", R.Inr(rows.Sum(r => r.Net)));
        return t.Build(Definition, $"Financial year {start}-{(start + 1) % 100:00}", clock, new ReportChart("stacked", "month", ["teacherNet", "staffNet"], "Net pay by month"),
            new Dictionary<string, object?> { ["teachers"] = null, ["staff"] = null });
    }
}
