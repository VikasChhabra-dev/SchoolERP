using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

using P = PermissionCatalog.Codes;

/// <summary>Renders a fee receipt to PDF (Infrastructure).</summary>
public interface IFeeReceiptPdf
{
    byte[] Render(ReceiptSnapshot receipt, SchoolHeader school, bool cancelled, string? cancellationReason, bool duplicate);
}

/// <summary>School name, address and logo for printed documents.</summary>
public sealed class SchoolHeaderProvider(IAppDbContext db, IFileStorage storage)
{
    public async Task<SchoolHeader> GetAsync(CancellationToken ct)
    {
        var school = await db.Schools.AsNoTracking().FirstAsync(ct);
        byte[]? logo = null;
        if (Guid.TryParse(school.LogoFileId, out var logoId))
        {
            var key = await db.FileAttachments.Where(f => f.Id == logoId).Select(f => f.StorageKey).FirstOrDefaultAsync(ct);
            if (key is not null && await storage.OpenReadAsync(key, ct) is { } stream)
            {
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                await stream.DisposeAsync();
                logo = ms.ToArray();
            }
        }
        return new SchoolHeader(school.Name, string.Join(", ", new[] { school.AddressLine1, school.AddressLine2, school.City, school.State, school.PostalCode }.Where(x => !string.IsNullOrWhiteSpace(x))),
            school.Phone, school.Email, school.Board.ToString(), school.AffiliationNumber, logo);
    }
}

/// <summary>Writes receipts for counter and online payments alike.</summary>
public sealed class ReceiptWriter(IAppDbContext db, FeeSettingsService settings, AttendanceCalendar calendar)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Next gap-free number for the current session, a frozen snapshot, and the receipt row. Call inside the payment's transaction.</summary>
    public async Task<FeeReceipt> NewAsync(Guid studentId, FeePayment payment, List<ReceiptLine> lines, string? collectorLabel, CancellationToken ct)
    {
        var prefix = (await settings.GetAsync(ct)).ReceiptPrefix;
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("Set a current academic session first.");
        var seq = await db.ReceiptSequences.FirstOrDefaultAsync(r => r.AcademicSessionId == session.Id, ct);
        if (seq is null) db.ReceiptSequences.Add(seq = new ReceiptSequence { AcademicSessionId = session.Id, Prefix = $"{prefix}/{session.Name}/", NextValue = 1 });
        var number = $"{seq.Prefix}{seq.NextValue:D5}";
        seq.NextValue++;

        await db.SaveChangesAsync(ct);   // demands and payment first, so the balance below is current
        var student = await db.Students.AsNoTracking().FirstAsync(s => s.Id == studentId, ct);
        var en = await db.StudentEnrollments.AsNoTracking().Where(e => e.StudentId == studentId).OrderByDescending(e => e.IsCurrent).ThenByDescending(e => e.EnrolledOn)
            .Select(e => new { ClassName = e.Section.Class.Name, SectionName = e.Section.Name, e.RollNumber }).FirstOrDefaultAsync(ct);
        var father = await db.ParentStudentMappings.AsNoTracking().Where(m => m.StudentId == studentId).OrderByDescending(m => m.Relationship == "Father").ThenByDescending(m => m.IsPrimaryContact)
            .Select(m => m.Parent.FullName).FirstOrDefaultAsync(ct);
        var balance = await db.FeeDemands.Where(d => d.StudentId == studentId && DemandEngine.Open.Contains(d.Status))
            .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount), ct) ?? 0;
        var collector = collectorLabel ?? await db.Users.AsNoTracking().Where(u => u.Id == payment.CollectedByUserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var local = TimeZoneInfo.ConvertTimeFromUtc(payment.PaidAt, await calendar.TimeZoneAsync(ct));
        var snap = new ReceiptSnapshot(number, payment.PaidAt, local.ToString("dd MMM yyyy, hh:mm tt"), StudentService.FullName(student), student.AdmissionNumber, en?.ClassName, en?.SectionName, en?.RollNumber, father,
            session.Name, lines, payment.Amount, FeeMath.InWords(payment.Amount), payment.Mode, payment.InstrumentNumber, payment.BankName, balance, collector, payment.Remarks);
        var receipt = new FeeReceipt
        {
            ReceiptNumber = number, FeePaymentId = payment.Id, StudentId = studentId, IssuedAt = payment.PaidAt, Amount = payment.Amount, BalanceAfter = balance,
            SnapshotJson = JsonSerializer.Serialize(snap, Json)
        };
        db.FeeReceipts.Add(receipt);
        return receipt;
    }

}

/// <summary>
/// Counter collection. Every payment belongs to the cashier's open shift for the day, is allocated to dues (oldest first
/// unless chosen), credited to the ledger and receipted with the next gap-free number for the session, all in one
/// transaction. A repeated submit with the same idempotency key returns the original receipt.
/// </summary>
public sealed class CollectionService(IAppDbContext db, FeeAccess access, DemandEngine engine, FeePosting posting, ReceiptWriter receipts,
    AttendanceCalendar calendar, IClock clock, SchoolHeaderProvider headers, IFeeReceiptPdf pdf, IValidator<CollectRequest> collectValidator,
    IValidator<ReasonRequest> reasonValidator)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---------------- Shifts ----------------

    public async Task<ShiftView?> CurrentShiftAsync(CancellationToken ct)
    {
        access.Require(P.FeesCollect);
        var today = await calendar.TodayAsync(ct);
        var uid = access.UserId;
        var s = await db.CashierCollections.AsNoTracking().Where(x => x.CashierUserId == uid && (x.BusinessDate == today || x.ClosedAt == null))
            .OrderByDescending(x => x.BusinessDate).FirstOrDefaultAsync(ct);
        return s is null ? null : (await ViewsAsync([s], ct))[0];
    }

    public async Task<ShiftView> OpenShiftAsync(OpenShiftRequest req, CancellationToken ct)
    {
        access.Require(P.FeesCollect);
        if (req.OpeningBalance < 0 || req.OpeningBalance > 1_000_000) throw new BusinessRuleException("Enter the cash in the drawer (0 or more).");
        var today = await calendar.TodayAsync(ct);
        var uid = access.UserId;
        var stale = await db.CashierCollections.AnyAsync(x => x.CashierUserId == uid && x.ClosedAt == null && x.BusinessDate < today, ct);
        if (stale) throw new BusinessRuleException("Close your counter from an earlier day first.");
        if (await db.CashierCollections.AnyAsync(x => x.CashierUserId == uid && x.BusinessDate == today, ct))
            throw new ConflictException("Your counter for today is already open (or was closed today).");
        var s = new CashierCollection { CashierUserId = uid, BusinessDate = today, OpenedAt = clock.UtcNow, OpeningBalance = req.OpeningBalance };
        db.CashierCollections.Add(s);
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    public async Task<ShiftView> CloseShiftAsync(Guid id, CloseShiftRequest req, CancellationToken ct)
    {
        access.Require(P.FeesCollect);
        if (req.DeclaredClosingCash < 0) throw new BusinessRuleException("Enter the cash counted in the drawer.");
        var s = await db.CashierCollections.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Counter");
        if (s.CashierUserId != access.UserId) throw new ForbiddenException("Only the cashier can close their own counter.");
        if (s.ClosedAt is not null) throw new BusinessRuleException("This counter is already closed.");
        var totals = await TotalsAsync([s.Id], ct);
        var t = totals.GetValueOrDefault(s.Id);
        s.SystemCashTotal = t?.Cash ?? 0;
        s.SystemNonCashTotal = t?.NonCash ?? 0;
        s.DeclaredClosingCash = req.DeclaredClosingCash;
        s.Variance = req.DeclaredClosingCash - (s.OpeningBalance + s.SystemCashTotal);
        s.ClosedAt = clock.UtcNow;
        posting.Audit("COUNTER_CLOSED", nameof(CashierCollection), s.Id, null, new { s.OpeningBalance, s.SystemCashTotal, s.SystemNonCashTotal, s.DeclaredClosingCash, s.Variance });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    public async Task<ShiftView> VerifyShiftAsync(Guid id, CancellationToken ct)
    {
        if (!access.Has(P.FinanceReports) && !access.Has(P.FeesConfigure)) throw new ForbiddenException();
        var s = await db.CashierCollections.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Counter");
        if (s.ClosedAt is null) throw new BusinessRuleException("The counter is still open.");
        if (s.CashierUserId == access.UserId) throw new ForbiddenException("Someone other than the cashier must verify the counter.");
        s.VerifiedBy = access.UserId;
        posting.Audit("COUNTER_VERIFIED", nameof(CashierCollection), s.Id, null, new { s.Variance });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    public async Task<IReadOnlyList<ShiftView>> ShiftsAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var f = from ?? today.AddDays(-30);
        var t = to ?? today;
        var q = db.CashierCollections.AsNoTracking().Where(x => x.BusinessDate >= f && x.BusinessDate <= t);
        if (!access.Has(P.FinanceReports) && !access.Has(P.FeesConfigure))
        {
            access.Require(P.FeesCollect);
            var uid = access.UserId;
            q = q.Where(x => x.CashierUserId == uid);
        }
        return await ViewsAsync(await q.OrderByDescending(x => x.BusinessDate).ThenBy(x => x.OpenedAt).ToListAsync(ct), ct);
    }

    private sealed record ShiftTotals(decimal Cash, decimal NonCash, int Receipts, Dictionary<string, decimal> ByMode);

    private async Task<Dictionary<Guid, ShiftTotals>> TotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var rows = await db.FeePayments.AsNoTracking().Where(p => p.CashierCollectionId != null && ids.Contains(p.CashierCollectionId.Value))
            .Select(p => new { Id = p.CashierCollectionId!.Value, p.Mode, p.Amount, Reversal = p.ReversalOfPaymentId != null }).ToListAsync(ct);
        return rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => new ShiftTotals(
            g.Where(r => r.Mode == PaymentMode.Cash).Sum(r => r.Amount), g.Where(r => r.Mode != PaymentMode.Cash).Sum(r => r.Amount), g.Count(r => !r.Reversal),
            g.GroupBy(r => r.Mode.ToString()).ToDictionary(m => m.Key, m => m.Sum(r => r.Amount))));
    }

    private async Task<List<ShiftView>> ViewsAsync(IReadOnlyList<CashierCollection> shifts, CancellationToken ct)
    {
        var totals = await TotalsAsync(shifts.Select(s => s.Id).ToList(), ct);
        var userIds = shifts.Select(s => s.CashierUserId).Concat(shifts.Where(s => s.VerifiedBy != null).Select(s => s.VerifiedBy!.Value)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var me = access.UserId;
        return shifts.Select(s =>
        {
            var t = totals.GetValueOrDefault(s.Id) ?? new ShiftTotals(0, 0, 0, []);
            var cash = s.ClosedAt is null ? t.Cash : s.SystemCashTotal;
            return new ShiftView(s.Id, s.CashierUserId, names.GetValueOrDefault(s.CashierUserId, "—"), s.BusinessDate, s.OpenedAt, s.ClosedAt, s.OpeningBalance,
                cash, s.ClosedAt is null ? t.NonCash : s.SystemNonCashTotal, t.Receipts, s.OpeningBalance + cash, s.DeclaredClosingCash, s.Variance,
                s.VerifiedBy is { } v ? names.GetValueOrDefault(v) : null, s.CashierUserId == me, t.ByMode);
        }).ToList();
    }

    // ---------------- Collect ----------------

    public async Task<ReceiptView> CollectAsync(Guid studentId, CollectRequest req, CancellationToken ct)
    {
        access.Require(P.FeesCollect);
        await collectValidator.ValidateAndThrowAsync(req, ct);
        if (!await db.Students.AnyAsync(s => s.Id == studentId, ct)) throw new NotFoundException("Student");
        var key = req.IdempotencyKey.Trim();
        if (await ExistingAsync(key, studentId, ct) is { } done) return done;

        var today = await calendar.TodayAsync(ct);
        var uid = access.UserId;
        var shift = await db.CashierCollections.AsNoTracking().FirstOrDefaultAsync(x => x.CashierUserId == uid && x.BusinessDate == today && x.ClosedAt == null, ct)
                    ?? throw new BusinessRuleException("Open your cash counter for today before collecting fees.");

        Guid receiptId = Guid.Empty;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                receiptId = await InTxAsync(async () =>
                {
                    await engine.ApplyLateFeesAsync(studentId, ct);
                    await db.SaveChangesAsync(ct);
                    var headOrder = await db.FeeCategories.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.DisplayOrder, ct);
                    var open = (await db.FeeDemands.Where(d => d.StudentId == studentId && DemandEngine.Open.Contains(d.Status)).ToListAsync(ct))
                        .OrderBy(d => d.DueDate).ThenBy(d => headOrder.GetValueOrDefault(d.FeeCategoryId, 999)).ThenBy(d => d.Description).ToList();
                    if (req.DemandIds is { Count: > 0 } chosen)
                    {
                        if (chosen.Any(id => open.All(d => d.Id != id))) throw new BusinessRuleException("One of the chosen dues is not outstanding any more. Refresh and try again.");
                        open = open.Where(d => chosen.Contains(d.Id)).ToList();
                    }
                    IReadOnlyList<(Guid DemandId, decimal Amount)> plan;
                    try { plan = FeeMath.Allocate(req.Amount, open.Select((d, i) => new FeeMath.OpenDemand(d.Id, d.Outstanding, d.DueDate, i)).ToList()); }
                    catch (InvalidOperationException e) { throw new BusinessRuleException(e.Message.Replace("The amount", "The amount entered") + " Collect only what is due."); }

                    var payment = new FeePayment
                    {
                        StudentId = studentId, Amount = req.Amount, Mode = req.Mode, Status = PaymentStatus.Success, PaidAt = clock.UtcNow,
                        InstrumentNumber = Blank(req.InstrumentNumber), BankName = Blank(req.BankName), CollectedByUserId = uid, CashierCollectionId = shift.Id,
                        IdempotencyKey = key, Remarks = Blank(req.Remarks)
                    };
                    db.FeePayments.Add(payment);
                    var lines = new List<ReceiptLine>();
                    var heads = await db.FeeCategories.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name, ct);
                    var instNames = await db.FeeInstallments.AsNoTracking().Where(i => open.Select(d => d.FeeInstallmentId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Name, ct);
                    foreach (var (demandId, amount) in plan)
                    {
                        var d = open.First(x => x.Id == demandId);
                        db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = payment.Id, FeeDemandId = d.Id, Amount = amount });
                        d.PaidAmount += amount;
                        d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
                        lines.Add(new ReceiptLine(heads.GetValueOrDefault(d.FeeCategoryId, "Fee"), d.Description, d.FeeInstallmentId is { } iid ? instNames.GetValueOrDefault(iid) : null, amount));
                    }
                    foreach (var g in plan.GroupBy(p => open.First(d => d.Id == p.DemandId).AcademicSessionId))
                        posting.Credit(studentId, g.Key, LedgerEntryType.Payment, g.Sum(x => x.Amount), nameof(FeePayment), payment.Id, $"Payment received ({Mode(req.Mode)})");

                    var receipt = await receipts.NewAsync(studentId, payment, lines, null, ct);
                    return receipt.Id;
                }, ct);
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 4) { }   // someone else touched the same dues or the receipt counter: try again
            catch (DbUpdateException)
            {
                // A double submit that raced past the first check hits the unique idempotency key: return the original receipt.
                if (await ExistingAsync(key, studentId, ct) is { } first) return first;
                throw;
            }
        }
        return await ReceiptAsync(receiptId, ct);
    }

    private async Task<ReceiptView?> ExistingAsync(string key, Guid studentId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var p = await db.FeePayments.AsNoTracking().Where(x => x.IdempotencyKey == key).Select(x => new { x.Id, x.StudentId }).FirstOrDefaultAsync(ct);
        if (p is null) return null;
        if (p.StudentId != studentId) throw new ConflictException("This payment reference was already used for another student.");
        var rid = await db.FeeReceipts.Where(r => r.FeePaymentId == p.Id).Select(r => r.Id).FirstAsync(ct);
        return await ReceiptAsync(rid, ct);
    }

    private async Task<T> InTxAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        });
    }

    public static string Mode(PaymentMode m) => m switch
    {
        PaymentMode.BankTransfer => "bank transfer", PaymentMode.Upi => "UPI", PaymentMode.CreditCard => "credit card", PaymentMode.DebitCard => "debit card",
        PaymentMode.NetBanking => "net banking", _ => m.ToString().ToLowerInvariant()
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------------- Receipts ----------------

    public async Task<ReceiptView> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var r = await db.FeeReceipts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Receipt");
        await access.EnsureCanSeeAsync(r.StudentId, ct);
        var cancelledBy = r.CancelledBy is { } c ? await db.Users.Where(u => u.Id == c).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        var refunded = await db.FeeRefunds.AnyAsync(x => x.FeePaymentId == r.FeePaymentId && x.Status != RefundStatus.Rejected, ct);
        return new ReceiptView(r.Id, r.StudentId, r.FeePaymentId, JsonSerializer.Deserialize<ReceiptSnapshot>(r.SnapshotJson, Json)!, r.IsCancelled, r.CancellationReason, cancelledBy,
            r.DuplicatePrintCount, !r.IsCancelled && !refunded && access.Has(P.ReceiptsCancel));
    }

    public async Task<PagedResult<ReceiptListItem>> ReceiptsAsync(ReceiptQuery q, CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var tz = await calendar.TimeZoneAsync(ct);
        var rq = db.FeeReceipts.AsNoTracking().AsQueryable();
        if (q.From is { } f) { var u = TimeZoneInfo.ConvertTimeToUtc(f.ToDateTime(TimeOnly.MinValue), tz); rq = rq.Where(r => r.IssuedAt >= u); }
        if (q.To is { } t) { var u = TimeZoneInfo.ConvertTimeToUtc(t.AddDays(1).ToDateTime(TimeOnly.MinValue), tz); rq = rq.Where(r => r.IssuedAt < u); }
        if (q.Mode is { } m) rq = rq.Where(r => r.FeePayment.Mode == m);
        if (q.Cancelled is { } c) rq = rq.Where(r => r.IsCancelled == c);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            rq = rq.Where(r => r.ReceiptNumber.ToLower().Contains(s) || db.Students.Any(st => st.Id == r.StudentId &&
                (st.AdmissionNumber.ToLower().Contains(s) || (st.FirstName + " " + (st.LastName ?? "")).ToLower().Contains(s))));
        }
        var total = await rq.CountAsync(ct);
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 200);
        var rows = await rq.OrderByDescending(r => r.IssuedAt).Skip((page - 1) * size).Take(size)
            .Select(r => new
            {
                r.Id, r.ReceiptNumber, r.IssuedAt, r.StudentId, r.Amount, r.IsCancelled, r.FeePayment.Mode, r.FeePayment.CollectedByUserId,
                St = db.Students.Where(s => s.Id == r.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
                Cls = db.StudentEnrollments.Where(e => e.StudentId == r.StudentId).OrderByDescending(e => e.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault()
            }).ToListAsync(ct);
        var ids = rows.Where(r => r.CollectedByUserId != null).Select(r => r.CollectedByUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new PagedResult<ReceiptListItem>(rows.Select(r => new ReceiptListItem(r.Id, r.ReceiptNumber, r.IssuedAt, r.StudentId,
            string.IsNullOrWhiteSpace(r.St.LastName) ? r.St.FirstName : $"{r.St.FirstName} {r.St.LastName}", r.St.AdmissionNumber, r.Cls, r.Amount, r.Mode,
            r.CollectedByUserId is { } u ? names.GetValueOrDefault(u) : null, r.IsCancelled)).ToList(), page, size, total);
    }

    /// <summary>The receipt as a PDF. A reprint at the counter (<paramref name="duplicate"/>) is counted and marked "Duplicate".</summary>
    public async Task<(byte[] Content, string FileName)> ReceiptPdfAsync(Guid id, bool duplicate, CancellationToken ct)
    {
        var view = await ReceiptAsync(id, ct);
        duplicate = duplicate && access.IsOffice;
        if (duplicate)
        {
            var row = await db.FeeReceipts.FirstAsync(r => r.Id == id, ct);
            row.DuplicatePrintCount++;
            await db.SaveChangesAsync(ct);
        }
        var bytes = pdf.Render(view.Snapshot, await headers.GetAsync(ct), view.IsCancelled, view.CancellationReason, duplicate);
        return (bytes, $"receipt-{view.Snapshot.ReceiptNumber.Replace('/', '-')}.pdf");
    }

    /// <summary>
    /// Cancels a receipt (wrong entry, bounced cheque). The original payment stays; a reversal payment with negative
    /// allocations is posted, dues reopen, the ledger is debited and the fee audit log records who and why.
    /// </summary>
    public async Task<ReceiptView> CancelReceiptAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        access.Require(P.ReceiptsCancel);
        await reasonValidator.ValidateAndThrowAsync(req, ct);
        var today = await calendar.TodayAsync(ct);
        var uid = access.UserId;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await InTxAsync(async () =>
                {
                    var r = await db.FeeReceipts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Receipt");
                    if (r.IsCancelled) throw new BusinessRuleException("This receipt is already cancelled.");
                    var p = await db.FeePayments.Include(x => x.Allocations).FirstAsync(x => x.Id == r.FeePaymentId, ct);
                    if (p.PaymentTransactionId is not null) throw new BusinessRuleException("Online payments are refunded, not cancelled.");
                    if (await db.FeeRefunds.AnyAsync(x => x.FeePaymentId == p.Id && x.Status != RefundStatus.Rejected, ct))
                        throw new BusinessRuleException("A refund exists for this payment, so the receipt can't be cancelled.");
                    var demandIds = p.Allocations.Select(a => a.FeeDemandId).ToList();
                    var demands = await db.FeeDemands.Where(d => demandIds.Contains(d.Id)).ToListAsync(ct);
                    if (demands.Any(d => DemandEngine.Closed.Contains(d.Status)))
                        throw new BusinessRuleException("Some of these dues were carried forward or cancelled since. Adjust the student's account instead.");
                    var shift = await db.CashierCollections.AsNoTracking().FirstOrDefaultAsync(x => x.CashierUserId == uid && x.BusinessDate == today && x.ClosedAt == null, ct);
                    var reversal = new FeePayment
                    {
                        StudentId = p.StudentId, Amount = -p.Amount, Mode = p.Mode, Status = PaymentStatus.Cancelled, PaidAt = clock.UtcNow, InstrumentNumber = p.InstrumentNumber,
                        BankName = p.BankName, CollectedByUserId = uid, CashierCollectionId = shift?.Id, IdempotencyKey = $"reversal:{p.Id}", ReversalOfPaymentId = p.Id,
                        Remarks = $"Receipt {r.ReceiptNumber} cancelled: {req.Reason.Trim()}"
                    };
                    db.FeePayments.Add(reversal);
                    foreach (var a in p.Allocations)
                    {
                        var d = demands.First(x => x.Id == a.FeeDemandId);
                        db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = reversal.Id, FeeDemandId = d.Id, Amount = -a.Amount });
                        d.PaidAmount -= a.Amount;
                        if (d.Status == DemandStatus.Waived && d.Outstanding > 0) d.Status = DemandStatus.Unpaid;
                        d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status == DemandStatus.Paid ? DemandStatus.Unpaid : d.Status);
                    }
                    foreach (var g in p.Allocations.GroupBy(a => demands.First(d => d.Id == a.FeeDemandId).AcademicSessionId))
                        posting.Debit(p.StudentId, g.Key, LedgerEntryType.Reversal, g.Sum(a => a.Amount), nameof(FeePayment), reversal.Id, $"Receipt {r.ReceiptNumber} cancelled: {req.Reason.Trim()}");
                    p.Status = PaymentStatus.Cancelled;
                    r.IsCancelled = true; r.CancelledBy = uid; r.CancellationReason = req.Reason.Trim();
                    posting.Audit("RECEIPT_CANCELLED", nameof(FeeReceipt), r.Id, new { r.ReceiptNumber, p.Amount, p.Mode }, new { req.Reason });
                    return true;
                }, ct);
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 4) { }
        }
        return await ReceiptAsync(id, ct);
    }
}
