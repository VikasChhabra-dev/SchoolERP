using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

using P = PermissionCatalog.Codes;

/// <summary>Collection, outstanding (defaulters), class/head summary and concession reports, with Excel; fee reminders; the fee dashboard.</summary>
public sealed class FeeReportService(IAppDbContext db, FeeAccess access, AttendanceCalendar calendar, ISpreadsheet sheets, NotificationQueue notices, FeePosting posting)
{
    private void RequireReports()
    {
        if (!access.Has(P.FinanceReports) && !access.Has(P.FeesConfigure)) throw new ForbiddenException("Fee reports need the finance reports permission.");
    }

    private async Task<(DateTime From, DateTime To)> UtcRangeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var tz = await calendar.TimeZoneAsync(ct);
        return (TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz), TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz));
    }

    private async Task<Guid> SessionAsync(Guid? sessionId, CancellationToken ct) =>
        sessionId ?? await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("Set a current academic session first.");

    // ---------------- Collection ----------------

    /// <summary>Money received in a date range (school-local days). Cancellations and refunds show as negative rows on the day they happened.</summary>
    public async Task<CollectionReportDto> CollectionAsync(DateOnly? from, DateOnly? to, PaymentMode? mode, CancellationToken ct)
    {
        RequireReports();
        var today = await calendar.TodayAsync(ct);
        var f = from ?? today; var t = to ?? today;
        if (t < f) throw new BusinessRuleException("The end date is before the start date.");
        if (t.DayNumber - f.DayNumber > 366) throw new BusinessRuleException("Choose at most a year.");
        var (uf, ut) = await UtcRangeAsync(f, t, ct);
        var tz = await calendar.TimeZoneAsync(ct);
        var q = db.FeePayments.AsNoTracking().Where(p => p.PaidAt >= uf && p.PaidAt < ut);
        if (mode is { } m) q = q.Where(p => p.Mode == m);
        var rows = await q.Select(p => new
        {
            p.Id, p.PaidAt, p.Amount, p.Mode, p.CollectedByUserId, p.ReversalOfPaymentId, p.StudentId,
            Receipt = db.FeeReceipts.Where(r => r.FeePaymentId == (p.ReversalOfPaymentId ?? p.Id)).Select(r => new { r.ReceiptNumber, r.IsCancelled }).FirstOrDefault(),
            St = db.Students.Where(s => s.Id == p.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
            Cls = db.StudentEnrollments.Where(e => e.StudentId == p.StudentId).OrderByDescending(e => e.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault()
        }).OrderBy(p => p.PaidAt).ToListAsync(ct);
        var names = await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var paymentIds = rows.Select(r => r.Id).ToList();
        var byHead = await db.FeePaymentAllocations.AsNoTracking().Where(a => paymentIds.Contains(a.FeePaymentId))
            .GroupBy(a => a.FeeDemand.FeeCategory.Name).Select(g => new NamedAmount(g.Key, g.Sum(a => a.Amount))).ToListAsync(ct);
        var list = rows.Select(r => new CollectionRow(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(r.PaidAt, tz)),
            (r.Receipt?.ReceiptNumber ?? "—") + (r.ReversalOfPaymentId is null ? "" : r.Amount < 0 && r.Receipt?.IsCancelled == true ? " (cancelled)" : " (refund)"),
            string.IsNullOrWhiteSpace(r.St.LastName) ? r.St.FirstName : $"{r.St.FirstName} {r.St.LastName}", r.St.AdmissionNumber, r.Cls, r.Mode, r.Amount,
            r.CollectedByUserId is { } u ? names.GetValueOrDefault(u) : null, r.Receipt?.IsCancelled ?? false)).ToList();
        return new CollectionReportDto(f, t, list.Sum(r => r.Amount), rows.Count(r => r.ReversalOfPaymentId is null),
            list.GroupBy(r => r.Mode.ToString()).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount)),
            byHead.OrderByDescending(h => h.Amount).ToList(),
            list.GroupBy(r => r.Date).OrderBy(g => g.Key).Select(g => new DayAmount(g.Key, g.Sum(r => r.Amount))).ToList(),
            list.GroupBy(r => r.CollectedBy ?? "—").Select(g => new NamedAmount(g.Key, g.Sum(r => r.Amount))).OrderByDescending(x => x.Amount).ToList(), list);
    }

    public async Task<(byte[] Content, string FileName)> CollectionExcelAsync(DateOnly? from, DateOnly? to, PaymentMode? mode, CancellationToken ct)
    {
        var r = await CollectionAsync(from, to, mode, ct);
        var detail = new Sheet("Receipts", ["Date", "Receipt", "Student", "Adm. no.", "Class", "Mode", "Amount", "Collected by"],
            r.Rows.Select(x => (IReadOnlyList<object?>)[x.Date.ToString("yyyy-MM-dd"), x.ReceiptNumber, x.StudentName, x.AdmissionNumber, x.ClassLabel, x.Mode.ToString(), x.Amount, x.CollectedBy]).ToList(),
            [$"Collection {r.From:dd MMM yyyy} – {r.To:dd MMM yyyy}. Total ₹{r.Total:#,##0.##} from {r.Receipts} receipts. Cancellations and refunds are negative."]);
        var modes = new Sheet("By mode", ["Mode", "Amount"], r.ByMode.Select(x => (IReadOnlyList<object?>)[x.Key, x.Value]).ToList());
        var heads = new Sheet("By fee head", ["Fee head", "Amount"], r.ByHead.Select(x => (IReadOnlyList<object?>)[x.Name, x.Amount]).ToList());
        return (sheets.Write([detail, modes, heads]), $"fee-collection-{r.From:yyyy-MM-dd}-to-{r.To:yyyy-MM-dd}.xlsx");
    }

    // ---------------- Outstanding / defaulters ----------------

    public async Task<IReadOnlyList<DefaulterRow>> DefaultersAsync(DefaulterQuery q, CancellationToken ct)
    {
        RequireReports();
        var today = await calendar.TodayAsync(ct);
        var session = await SessionAsync(null, ct);
        var open = db.FeeDemands.AsNoTracking().Where(d => DemandEngine.Open.Contains(d.Status));
        var rows = await open.GroupBy(d => d.StudentId).Select(g => new
        {
            StudentId = g.Key,
            Outstanding = g.Sum(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount),
            Overdue = g.Where(d => d.DueDate < today).Sum(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount),
            Oldest = g.Where(d => d.DueDate < today).Min(d => (DateOnly?)d.DueDate),
            Count = g.Where(d => d.DueDate < today).Select(d => d.FeeInstallmentId).Distinct().Count()
        }).Where(x => x.Overdue > 0).ToListAsync(ct);
        var ids = rows.Select(r => r.StudentId).ToList();
        var info = await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new
        {
            s.Id, s.FirstName, s.LastName, s.AdmissionNumber,
            En = s.Enrollments.Where(e => e.AcademicSessionId == session).OrderByDescending(e => e.IsCurrent)
                .Select(e => new { e.SectionId, e.Section.ClassId, ClassName = e.Section.Class.Name, Order = e.Section.Class.DisplayOrder, SectionName = e.Section.Name, e.RollNumber }).FirstOrDefault(),
            Parent = s.Parents.OrderByDescending(p => p.IsPrimaryContact).Select(p => new { p.Parent.FullName, p.Parent.Mobile }).FirstOrDefault()
        }).ToDictionaryAsync(s => s.Id, ct);
        return rows.Where(r => info.ContainsKey(r.StudentId)).Select(r => (r, s: info[r.StudentId]))
            .Where(x => (q.ClassId is null || x.s.En?.ClassId == q.ClassId) && (q.SectionId is null || x.s.En?.SectionId == q.SectionId)
                        && today.DayNumber - x.r.Oldest!.Value.DayNumber >= q.MinDays)
            .OrderBy(x => x.s.En?.Order ?? 999).ThenBy(x => x.s.En?.SectionName).ThenBy(x => x.s.En?.RollNumber ?? 999)
            .Select(x => new DefaulterRow(x.r.StudentId, string.IsNullOrWhiteSpace(x.s.LastName) ? x.s.FirstName : $"{x.s.FirstName} {x.s.LastName}", x.s.AdmissionNumber,
                x.s.En?.ClassName, x.s.En?.SectionName, x.s.En?.RollNumber, x.s.Parent?.FullName, x.s.Parent?.Mobile, x.r.Overdue, x.r.Outstanding, x.r.Oldest!.Value,
                today.DayNumber - x.r.Oldest!.Value.DayNumber, x.r.Count)).ToList();
    }

    public async Task<(byte[] Content, string FileName)> DefaultersExcelAsync(DefaulterQuery q, CancellationToken ct)
    {
        var rows = await DefaultersAsync(q, ct);
        var sheet = new Sheet("Overdue fees", ["Class", "Section", "Roll", "Student", "Adm. no.", "Parent", "Mobile", "Overdue", "Total outstanding", "Oldest due", "Days overdue"],
            rows.Select(r => (IReadOnlyList<object?>)[r.ClassName, r.SectionName, r.RollNumber, r.StudentName, r.AdmissionNumber, r.ParentName, r.ParentMobile, r.Overdue, r.Outstanding,
                r.OldestDue.ToString("yyyy-MM-dd"), r.DaysOverdue]).ToList(),
            [$"{rows.Count} students with overdue fees, ₹{rows.Sum(r => r.Overdue):#,##0.##} overdue in all."]);
        return (sheets.Write([sheet]), "fee-defaulters.xlsx");
    }

    /// <summary>Queues a fee reminder (in-app now, push in Phase 12) to the parents and student for each chosen student with overdue fees.</summary>
    public async Task<RemindResult> RemindAsync(RemindRequest req, CancellationToken ct)
    {
        if (!access.Has(P.FeesCollect) && !access.Has(P.FinanceReports)) throw new ForbiddenException();
        if (req.StudentIds.Count is 0 or > 500) throw new BusinessRuleException("Choose between 1 and 500 students.");
        var today = await calendar.TodayAsync(ct);
        var overdue = await db.FeeDemands.Where(d => req.StudentIds.Contains(d.StudentId) && DemandEngine.Open.Contains(d.Status) && d.DueDate < today)
            .GroupBy(d => d.StudentId).Select(g => new { g.Key, Amount = g.Sum(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount) })
            .Where(x => x.Amount > 0).ToListAsync(ct);
        var names = await db.Students.Where(s => overdue.Select(o => o.Key).Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FirstName, ct);
        var recipients = 0;
        foreach (var o in overdue)
        {
            var users = await notices.StudentAndParentUsersAsync([o.Key], ct);
            recipients += users.Count;
            await notices.AddAsync(users, new Notice("FEE_REMINDER",
                "Fee reminder", $"Fees of ₹{o.Amount:#,##0.##} for {names[o.Key]} are overdue. Please pay at the school office.",
                "शुल्क अनुस्मारक", $"{names[o.Key]} का ₹{o.Amount:#,##0.##} शुल्क बकाया है। कृपया विद्यालय कार्यालय में जमा करें।",
                new { studentId = o.Key, date = today.ToString("yyyy-MM-dd") }), ct);
        }
        posting.Audit("FEE_REMINDERS_SENT", "Student", Guid.Empty, null, new { students = overdue.Count, recipients });
        await db.SaveChangesAsync(ct);
        return new RemindResult(overdue.Count, recipients);
    }

    // ---------------- Session summary ----------------

    public async Task<FeeSummaryReport> SummaryAsync(Guid? sessionId, CancellationToken ct)
    {
        RequireReports();
        var sid = await SessionAsync(sessionId, ct);
        var sessionName = await db.AcademicSessions.Where(s => s.Id == sid).Select(s => s.Name).FirstAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var demands = (await db.FeeDemands.AsNoTracking().Where(d => d.AcademicSessionId == sid && d.Status != DemandStatus.Cancelled)
            .Select(d => new
            {
                d.StudentId, d.GrossAmount, d.DiscountAmount, d.LateFeeAmount, d.PaidAmount, d.DueDate, d.Status, Head = d.FeeCategory.Name,
                Cls = db.StudentEnrollments.Where(e => e.StudentId == d.StudentId && e.AcademicSessionId == sid).OrderByDescending(e => e.IsCurrent)
                    .Select(e => new { e.Section.ClassId, e.Section.Class.Name, e.Section.Class.DisplayOrder }).FirstOrDefault()
            }).ToListAsync(ct))
            .Select(d => new Dm(d.StudentId, d.GrossAmount, d.DiscountAmount, d.LateFeeAmount, d.PaidAmount, d.DueDate, d.Status, d.Head,
                d.Cls?.ClassId, d.Cls?.Name, d.Cls?.DisplayOrder ?? 999)).ToList();
        ClassSummaryRow Row(Guid id, string name, IReadOnlyList<Dm> l)
        {
            decimal gross = l.Sum(x => x.Gross), disc = l.Sum(x => x.Discount), late = l.Sum(x => x.Late), paid = l.Sum(x => x.Paid);
            var openRows = l.Where(x => DemandEngine.Open.Contains(x.Status)).ToList();
            var outstanding = openRows.Sum(x => x.Gross - x.Discount + x.Late - x.Paid);
            var overdue = openRows.Where(x => x.Due < today).Sum(x => x.Gross - x.Discount + x.Late - x.Paid);
            var net = gross - disc + late;
            return new ClassSummaryRow(id, name, l.Select(x => x.StudentId).Distinct().Count(), gross, disc, late, paid, outstanding, overdue, net == 0 ? 0 : Math.Round(paid * 100 / net, 1));
        }
        var classes = demands.Where(d => d.ClassId is not null).GroupBy(d => new { ClassId = d.ClassId!.Value, d.ClassName, d.Order }).OrderBy(g => g.Key.Order)
            .Select(g => Row(g.Key.ClassId, g.Key.ClassName!, g.ToList())).ToList();
        return new FeeSummaryReport(sessionName, classes,
            demands.GroupBy(d => d.Head).Select(g => new NamedAmount(g.Key, g.Sum(d => d.Gross - d.Discount + d.Late))).OrderByDescending(x => x.Amount).ToList(),
            demands.GroupBy(d => d.Head).Select(g => new NamedAmount(g.Key, g.Sum(d => d.Paid))).OrderByDescending(x => x.Amount).ToList(),
            Row(Guid.Empty, "All classes", demands));
    }

    private sealed record Dm(Guid StudentId, decimal Gross, decimal Discount, decimal Late, decimal Paid, DateOnly Due, DemandStatus Status, string Head, Guid? ClassId, string? ClassName, int Order);

    public async Task<(byte[] Content, string FileName)> SummaryExcelAsync(Guid? sessionId, CancellationToken ct)
    {
        var r = await SummaryAsync(sessionId, ct);
        var rows = r.Classes.Append(r.Total).Select(c => (IReadOnlyList<object?>)[c.ClassName, c.Students, c.Gross, c.Discount, c.LateFee, c.Collected, c.Outstanding, c.Overdue, c.CollectionRate]).ToList();
        return (sheets.Write([
            new Sheet("By class", ["Class", "Students", "Fees", "Concessions", "Late fees", "Collected", "Outstanding", "Overdue", "Collected %"], rows, [$"Session {r.SessionName}"]),
            new Sheet("By fee head", ["Fee head", "Due (net)", "Collected"], r.HeadDemand.Select(h => (IReadOnlyList<object?>)[h.Name, h.Amount, r.HeadCollected.FirstOrDefault(c => c.Name == h.Name)?.Amount ?? 0]).ToList())
        ]), $"fee-summary-{r.SessionName}.xlsx");
    }

    // ---------------- Concessions ----------------

    public async Task<IReadOnlyList<ConcessionRow>> ConcessionsAsync(Guid? sessionId, CancellationToken ct)
    {
        RequireReports();
        var sid = await SessionAsync(sessionId, ct);
        var users = await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var list = await db.FeeConcessions.AsNoTracking().Where(c => c.AcademicSessionId == sid && c.IsActive).Select(c => new
        {
            c, St = db.Students.Where(s => s.Id == c.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
            Cls = db.StudentEnrollments.Where(e => e.StudentId == c.StudentId && e.AcademicSessionId == sid).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault(),
            Head = db.FeeCategories.Where(h => h.Id == c.FeeCategoryId).Select(h => h.Name).FirstOrDefault()
        }).ToListAsync(ct);
        var discounts = await db.FeeDemands.Where(d => d.AcademicSessionId == sid && d.DiscountAmount > 0 && d.Status != DemandStatus.Cancelled)
            .GroupBy(d => d.StudentId).Select(g => new { g.Key, Amount = g.Sum(d => d.DiscountAmount) }).ToDictionaryAsync(g => g.Key, g => g.Amount, ct);
        return list.OrderBy(x => x.Cls).ThenBy(x => x.St.FirstName).Select(x => new ConcessionRow(x.c.StudentId,
            string.IsNullOrWhiteSpace(x.St.LastName) ? x.St.FirstName : $"{x.St.FirstName} {x.St.LastName}", x.St.AdmissionNumber, x.Cls, x.c.Kind,
            x.c.Type == DiscountType.Percentage ? $"{x.c.Value:0.##}%" : $"₹{x.c.Value:#,##0.##}", x.Head, discounts.GetValueOrDefault(x.c.StudentId), x.c.Reason,
            users.GetValueOrDefault(x.c.ApprovedBy))).ToList();
    }

    public async Task<(byte[] Content, string FileName)> ConcessionsExcelAsync(Guid? sessionId, CancellationToken ct)
    {
        var rows = await ConcessionsAsync(sessionId, ct);
        return (sheets.Write([new Sheet("Concessions", ["Student", "Adm. no.", "Class", "Kind", "Terms", "Fee head", "Total concession this session", "Reason", "Approved by"],
            rows.Select(r => (IReadOnlyList<object?>)[r.StudentName, r.AdmissionNumber, r.ClassLabel, r.Kind.ToString(), r.Terms, r.HeadName ?? "All heads", r.AmountThisSession, r.Reason, r.ApprovedBy]).ToList(),
            ["The total is the student's concession on all dues this session (one student can have several concessions)."])]), "fee-concessions.xlsx");
    }

    // ---------------- Dashboard ----------------

    public async Task<FeeDashboard> DashboardAsync(CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var today = await calendar.TodayAsync(ct);
        var tz = await calendar.TimeZoneAsync(ct);
        var (d0, d1) = await UtcRangeAsync(today, today, ct);
        var (w0, _) = await UtcRangeAsync(today.AddDays(-6), today, ct);
        var (m0, _) = await UtcRangeAsync(new DateOnly(today.Year, today.Month, 1), today, ct);
        var payments = await db.FeePayments.AsNoTracking().Where(p => p.PaidAt >= (w0 < m0 ? w0 : m0) && p.PaidAt < d1)
            .Select(p => new { p.PaidAt, p.Amount, p.ReversalOfPaymentId }).ToListAsync(ct);
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var demands = await db.FeeDemands.AsNoTracking().Where(d => d.AcademicSessionId == session || DemandEngine.Open.Contains(d.Status))
            .Where(d => d.Status != DemandStatus.Cancelled && d.Status != DemandStatus.CarriedForward)
            .Select(d => new { d.StudentId, d.AcademicSessionId, d.PaidAmount, Out = d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount, d.DueDate, d.Status }).ToListAsync(ct);
        var open = demands.Where(d => DemandEngine.Open.Contains(d.Status)).ToList();
        var recent = await db.FeeReceipts.AsNoTracking().OrderByDescending(r => r.IssuedAt).Take(8).Select(r => new
        {
            r.Id, r.ReceiptNumber, r.IssuedAt, r.StudentId, r.Amount, r.IsCancelled, r.FeePayment.Mode, r.FeePayment.CollectedByUserId,
            St = db.Students.Where(s => s.Id == r.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
            Cls = db.StudentEnrollments.Where(e => e.StudentId == r.StudentId).OrderByDescending(e => e.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault()
        }).ToListAsync(ct);
        var names = await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new FeeDashboard(
            payments.Where(p => p.PaidAt >= d0).Sum(p => p.Amount), payments.Count(p => p.PaidAt >= d0 && p.ReversalOfPaymentId == null),
            payments.Where(p => p.PaidAt >= m0).Sum(p => p.Amount),
            demands.Where(d => d.AcademicSessionId == session).Sum(d => d.PaidAmount), open.Sum(d => d.Out), open.Where(d => d.DueDate < today).Sum(d => d.Out),
            open.Where(d => d.DueDate < today && d.Out > 0).Select(d => d.StudentId).Distinct().Count(),
            await db.FeeRefunds.CountAsync(r => r.Status == RefundStatus.Requested || r.Status == RefundStatus.Approved, ct),
            await db.CashierCollections.CountAsync(c => c.ClosedAt == null, ct),
            Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(day => new DayAmount(day,
                payments.Where(p => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(p.PaidAt, tz)) == day).Sum(p => p.Amount))).ToList(),
            recent.Select(r => new ReceiptListItem(r.Id, r.ReceiptNumber, r.IssuedAt, r.StudentId, string.IsNullOrWhiteSpace(r.St.LastName) ? r.St.FirstName : $"{r.St.FirstName} {r.St.LastName}",
                r.St.AdmissionNumber, r.Cls, r.Amount, r.Mode, r.CollectedByUserId is { } u ? names.GetValueOrDefault(u) : null, r.IsCancelled)).ToList());
    }
}
