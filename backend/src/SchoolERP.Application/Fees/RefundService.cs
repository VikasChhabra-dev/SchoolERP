using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

using P = PermissionCatalog.Codes;

/// <summary>
/// Refunds: Requested → Approved (by someone with fees.refund.approve other than the requester) → Completed (money paid
/// back offline; gateway refunds arrive in Phase 10), or Rejected. Completion posts a negative payment that takes the
/// money back off the dues it paid (latest dues first), debits the ledger and, for leavers and deposits, cancels those dues.
/// </summary>
public sealed class RefundService(IAppDbContext db, FeeAccess access, FeePosting posting, DemandEngine engine, StudentFeeService accounts,
    AttendanceCalendar calendar, IClock clock, IValidator<RequestRefundRequest> requestValidator, IValidator<CompleteRefundRequest> completeValidator,
    IValidator<ReasonRequest> reasonValidator, Payments.GatewayConfigService gateways)
{
    public async Task<IReadOnlyList<RefundView>> ListAsync(RefundStatus? status, CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        return await accounts.RefundsForAsync(null, ct, status);
    }

    private async Task<RefundView> ViewAsync(Guid id, CancellationToken ct)
    {
        var sid = await db.FeeRefunds.Where(r => r.Id == id).Select(r => r.StudentId).FirstAsync(ct);
        return (await accounts.RefundsForAsync(sid, ct)).First(r => r.Id == id);
    }

    public async Task<decimal> RefundableAsync(Guid paymentId, CancellationToken ct)
    {
        var p = await db.FeePayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct) ?? throw new NotFoundException("Payment");
        var used = await db.FeeRefunds.Where(r => r.FeePaymentId == paymentId && r.Status != RefundStatus.Rejected && r.Status != RefundStatus.Failed).SumAsync(r => (decimal?)r.Amount, ct) ?? 0;
        return p.Amount - used;
    }

    public async Task<RefundView> RequestAsync(RequestRefundRequest req, CancellationToken ct)
    {
        access.Require(P.FeesRefundRequest);
        await requestValidator.ValidateAndThrowAsync(req, ct);
        var id = await RequestCoreAsync(req, ct);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(id, ct);
    }

    internal async Task<Guid> RequestCoreAsync(RequestRefundRequest req, CancellationToken ct)
    {
        var p = await db.FeePayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.PaymentId, ct) ?? throw new NotFoundException("Payment");
        if (p.ReversalOfPaymentId is not null || p.Amount <= 0) throw new BusinessRuleException("Only a payment received can be refunded.");
        if (p.Status is PaymentStatus.Cancelled) throw new BusinessRuleException("This payment's receipt was cancelled.");
        var left = await RefundableAsync(p.Id, ct);
        if (req.Amount > left) throw new BusinessRuleException($"At most ₹{left:0.##} of this payment can still be refunded.");
        var r = new FeeRefund
        {
            StudentId = p.StudentId, FeePaymentId = p.Id, Amount = req.Amount, Reason = req.Reason, Notes = req.Notes.Trim(), Status = RefundStatus.Requested,
            RequestedBy = access.UserId, CancelDemands = req.CancelDemands
        };
        db.FeeRefunds.Add(r);
        posting.Audit("REFUND_REQUESTED", nameof(FeeRefund), r.Id, null, new { req.PaymentId, req.Amount, req.Reason, req.Notes });
        return r.Id;
    }

    public async Task<RefundView> ApproveAsync(Guid id, CancellationToken ct)
    {
        access.Require(P.FeesRefundApprove);
        var r = await db.FeeRefunds.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Refund");
        if (r.Status != RefundStatus.Requested) throw new BusinessRuleException("Only a requested refund can be approved.");
        if (r.RequestedBy == access.UserId) throw new ForbiddenException("A refund must be approved by someone other than the person who requested it.");
        if (await RefundableAsync(r.FeePaymentId, ct) < 0) throw new BusinessRuleException("The payment no longer has that much left to refund.");
        r.Status = RefundStatus.Approved; r.ApprovedBy = access.UserId; r.ApprovedAt = clock.UtcNow;
        posting.Audit("REFUND_APPROVED", nameof(FeeRefund), r.Id, null, new { r.Amount });
        await db.SaveChangesAsync(ct);
        return await ViewAsync(id, ct);
    }

    public async Task<RefundView> RejectAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        access.Require(P.FeesRefundApprove);
        await reasonValidator.ValidateAndThrowAsync(req, ct);
        var r = await db.FeeRefunds.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Refund");
        if (r.Status is not (RefundStatus.Requested or RefundStatus.Approved)) throw new BusinessRuleException("This refund can't be rejected now.");
        r.Status = RefundStatus.Rejected; r.RejectionReason = req.Reason.Trim(); r.ApprovedBy = access.UserId; r.ApprovedAt = clock.UtcNow;
        posting.Audit("REFUND_REJECTED", nameof(FeeRefund), r.Id, null, new { req.Reason });
        await db.SaveChangesAsync(ct);
        return await ViewAsync(id, ct);
    }

    public static bool IsGateway(PaymentMode m) => m is PaymentMode.Razorpay or PaymentMode.Cashfree;

    /// <summary>
    /// Pays out an approved refund. For counter payments it is recorded as paid offline (cash from the open counter, or a
    /// cheque/transfer reference). For online payments the gateway refund API is called first; the refund is then Processing
    /// until the gateway confirms it (webhook or status check) and Completed after. Any advance on the payment is refunded
    /// first; the rest comes off the latest dues it paid.
    /// </summary>
    public async Task<RefundView> CompleteAsync(Guid id, CompleteRefundRequest req, CancellationToken ct)
    {
        if (!access.Has(P.FeesCollect) && !access.Has(P.FeesRefundApprove)) throw new ForbiddenException();
        await completeValidator.ValidateAndThrowAsync(req, ct);
        var today = await calendar.TodayAsync(ct);
        var uid = access.UserId;
        var pre = await db.FeeRefunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Refund");
        if (pre.Status != RefundStatus.Approved) throw new BusinessRuleException("Only an approved refund can be paid out.");
        var original = await db.FeePayments.AsNoTracking().FirstAsync(x => x.Id == pre.FeePaymentId, ct);
        var mode = req.Mode;
        string? reference = req.Reference?.Trim();
        Payments.GatewayRefund? gw = null;
        if (IsGateway(original.Mode))
        {
            // Online payments go back the way they came, through the gateway.
            var txn = await db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == original.PaymentTransactionId, ct);
            var cfg = await gateways.ForAsync(txn.Gateway, ct) ?? throw new BusinessRuleException($"{txn.Gateway} isn't configured any more, so the refund can't be sent.");
            try
            {
                gw = await gateways.Adapter(txn.Gateway).RefundAsync(gateways.Credentials(cfg), txn.GatewayOrderId, txn.GatewayPaymentId!, pre.Amount,
                    $"RF{pre.Id:N}"[..20], pre.Notes.Length > 100 ? pre.Notes[..100] : pre.Notes, ct);
            }
            catch (Exception e) when (e is Payments.GatewayException or HttpRequestException or TaskCanceledException)
            {
                throw new BusinessRuleException($"{txn.Gateway} didn't accept the refund: {e.Message}");
            }
            if (gw.State == Payments.GatewayRefundState.Failed) throw new BusinessRuleException($"{txn.Gateway} refused the refund: {gw.Message}");
            mode = original.Mode; reference = gw.RefundId;
        }
        else if (IsGateway(req.Mode)) throw new BusinessRuleException("This payment was made at the counter; refund it offline.");

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var r = await db.FeeRefunds.FirstAsync(x => x.Id == id, ct);
            if (r.Status != RefundStatus.Approved) throw new BusinessRuleException("Only an approved refund can be paid out.");
            var p = await db.FeePayments.Include(x => x.Allocations).FirstAsync(x => x.Id == r.FeePaymentId, ct);
            if (p.Status == PaymentStatus.Cancelled) throw new BusinessRuleException("The receipt for this payment was cancelled.");

            var shift = mode == PaymentMode.Cash
                ? await db.CashierCollections.AsNoTracking().FirstOrDefaultAsync(x => x.CashierUserId == uid && x.BusinessDate == today && x.ClosedAt == null, ct)
                : null;
            if (mode == PaymentMode.Cash && shift is null) throw new BusinessRuleException("Open your cash counter to pay a refund in cash.");
            var outgo = new FeePayment
            {
                StudentId = p.StudentId, Amount = -r.Amount, Mode = mode, Status = PaymentStatus.Refunded, PaidAt = clock.UtcNow, InstrumentNumber = reference,
                CollectedByUserId = uid, CashierCollectionId = shift?.Id, IdempotencyKey = $"refund:{r.Id}", ReversalOfPaymentId = p.Id, Remarks = $"Refund: {r.Notes}"
            };
            db.FeePayments.Add(outgo);
            await TakeBackAsync(p, outgo, r, ct);
            var refundedSoFar = await db.FeeRefunds.Where(x => x.FeePaymentId == p.Id && (x.Status == RefundStatus.Completed || x.Status == RefundStatus.Processing)).SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
            p.Status = refundedSoFar + r.Amount >= p.Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
            r.Status = gw is { State: Payments.GatewayRefundState.Pending } ? RefundStatus.Processing : RefundStatus.Completed;
            r.CompletedAt = r.Status == RefundStatus.Completed ? clock.UtcNow : null;
            r.CompletedBy = uid; r.RefundMode = mode; r.RefundReference = reference; r.RefundPaymentId = outgo.Id; r.GatewayRefundId = gw?.RefundId;
            posting.Audit(gw is null ? "REFUND_COMPLETED" : "REFUND_SENT_TO_GATEWAY", nameof(FeeRefund), r.Id, null, new { r.Amount, mode, reference, gatewayState = gw?.State.ToString() });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await ViewAsync(id, ct);
    }

    /// <summary>Takes the refund off the payment: its advance (unallocated money) first, then the latest dues it paid.</summary>
    private async Task TakeBackAsync(FeePayment p, FeePayment outgo, FeeRefund r, CancellationToken ct)
    {
        var advance = (await Payments.OnlinePaymentService.UnallocatedAsync(db, [p.Id], ct))[p.Id];
        var left = r.Amount;
        var fromAdvance = Math.Min(left, Math.Max(0, advance));
        if (fromAdvance > 0)
        {
            var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => s.Id).FirstAsync(ct);
            posting.Debit(p.StudentId, session, LedgerEntryType.Refund, fromAdvance, nameof(FeeRefund), r.Id, $"Refund of advance ({CollectionService.Mode(outgo.Mode)})");
            left -= fromAdvance;
        }
        if (left <= 0) return;
        var others = await db.FeePaymentAllocations.Where(a => a.FeePayment.ReversalOfPaymentId == p.Id).ToListAsync(ct);
        var net = p.Allocations.GroupBy(a => a.FeeDemandId).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount) + others.Where(o => o.FeeDemandId == g.Key).Sum(o => o.Amount));
        var demandIds = net.Keys.ToList();
        var demands = await db.FeeDemands.Where(d => demandIds.Contains(d.Id)).ToListAsync(ct);
        foreach (var d in demands.OrderByDescending(d => d.DueDate))
        {
            if (left <= 0) break;
            var take = Math.Min(left, Math.Min(net[d.Id], d.PaidAmount));
            if (take <= 0) continue;
            db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = outgo.Id, FeeDemandId = d.Id, Amount = -take });
            d.PaidAmount -= take;
            left -= take;
            posting.Debit(d.StudentId, d.AcademicSessionId, LedgerEntryType.Refund, take, nameof(FeeRefund), r.Id, $"Refund paid ({CollectionService.Mode(outgo.Mode)}) · {d.Description}");
            if (d.Status is DemandStatus.Paid or DemandStatus.Waived) d.Status = DemandStatus.Unpaid;
            d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
            if (r.CancelDemands && d.PaidAmount == 0 && DemandEngine.Open.Contains(d.Status)) engine.Cancel(d, "refunded");
        }
        if (left > 0) throw new BusinessRuleException("The refund is larger than what this payment paid on dues that are still open.");
    }

    /// <summary>
    /// Gateway's word on a refund (webhook or status check). Processed → Completed. Failed → the money never left, so the
    /// refund payment is reversed: the dues it took back are paid again and the ledger is credited.
    /// </summary>
    public async Task<bool> ApplyGatewayStatusAsync(string gatewayRefundId, Payments.GatewayRefundState state, string? message, CancellationToken ct)
    {
        var found = false;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var r = await db.FeeRefunds.FirstOrDefaultAsync(x => x.GatewayRefundId == gatewayRefundId, ct);
            found = r is not null;
            if (r is null || r.Status is not (RefundStatus.Processing or RefundStatus.Completed)) return;
            if (state == Payments.GatewayRefundState.Processed && r.Status == RefundStatus.Processing)
            {
                r.Status = RefundStatus.Completed; r.CompletedAt = clock.UtcNow;
                posting.Audit("GATEWAY_REFUND_PROCESSED", nameof(FeeRefund), r.Id, null, new { gatewayRefundId });
            }
            else if (state == Payments.GatewayRefundState.Failed)
            {
                var outgo = await db.FeePayments.Include(x => x.Allocations).FirstAsync(x => x.Id == r.RefundPaymentId, ct);
                var back = new FeePayment
                {
                    StudentId = outgo.StudentId, Amount = r.Amount, Mode = outgo.Mode, Status = PaymentStatus.Success, PaidAt = clock.UtcNow, InstrumentNumber = gatewayRefundId,
                    IdempotencyKey = $"refund-failed:{r.Id}", ReversalOfPaymentId = outgo.ReversalOfPaymentId, Remarks = $"Gateway refund failed: {message}"
                };
                db.FeePayments.Add(back);
                var ids = outgo.Allocations.Select(a => a.FeeDemandId).ToList();
                var demands = await db.FeeDemands.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
                foreach (var a in outgo.Allocations)
                {
                    var d = demands.First(x => x.Id == a.FeeDemandId);
                    db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = back.Id, FeeDemandId = d.Id, Amount = -a.Amount });
                    d.PaidAmount += -a.Amount;
                    if (d.Status == DemandStatus.Cancelled) { d.Status = DemandStatus.Unpaid; posting.Debit(d.StudentId, d.AcademicSessionId, LedgerEntryType.Adjustment, d.NetAmount, nameof(FeeDemand), d.Id, $"Reinstated: refund failed · {d.Description}"); }
                    d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
                    posting.Credit(d.StudentId, d.AcademicSessionId, LedgerEntryType.Reversal, -a.Amount, nameof(FeeRefund), r.Id, $"Refund failed at the gateway · {d.Description}");
                }
                var toAdvance = r.Amount + outgo.Allocations.Sum(a => a.Amount);   // part that came from the advance
                if (toAdvance > 0)
                {
                    var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => s.Id).FirstAsync(ct);
                    posting.Credit(outgo.StudentId, session, LedgerEntryType.Reversal, toAdvance, nameof(FeeRefund), r.Id, "Refund failed at the gateway · advance restored");
                }
                var original = await db.FeePayments.FirstAsync(x => x.Id == outgo.ReversalOfPaymentId, ct);
                original.Status = PaymentStatus.Success;
                r.Status = RefundStatus.Failed; r.CompletedAt = null; r.RejectionReason = string.IsNullOrWhiteSpace(message) ? "The gateway couldn't complete the refund." : message;
                posting.Audit("GATEWAY_REFUND_FAILED", nameof(FeeRefund), r.Id, null, new { gatewayRefundId, message });
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return found;
    }

    /// <summary>Asks the gateway about a refund still processing.</summary>
    public async Task<RefundView> CheckGatewayAsync(Guid id, CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var r = await db.FeeRefunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Refund");
        if (r.Status != RefundStatus.Processing || r.GatewayRefundId is null) return await ViewAsync(id, ct);
        var original = await db.FeePayments.AsNoTracking().FirstAsync(x => x.Id == r.FeePaymentId, ct);
        var txn = await db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == original.PaymentTransactionId, ct);
        var cfg = await gateways.ForAsync(txn.Gateway, ct) ?? throw new BusinessRuleException($"{txn.Gateway} isn't configured.");
        var g = await gateways.Adapter(txn.Gateway).GetRefundAsync(gateways.Credentials(cfg), txn.GatewayOrderId, txn.GatewayPaymentId!, r.GatewayRefundId, ct);
        if (g.State != Payments.GatewayRefundState.Pending) await ApplyGatewayStatusAsync(r.GatewayRefundId, g.State, g.Message, ct);
        return await ViewAsync(id, ct);
    }
}

/// <summary>Fee clearance for a transfer certificate, and the leaving settlement for a student.</summary>
public sealed class SettlementService(IAppDbContext db, FeeAccess access, FeeSettingsService settings, DemandEngine engine, FeePosting posting, RefundService refunds,
    IClock clock)
{
    /// <summary>Dues up to <paramref name="leavingDate"/> still unpaid (what blocks a TC when the school requires clearance).</summary>
    public async Task<decimal> DuesUpToAsync(Guid studentId, DateOnly leavingDate, CancellationToken ct) =>
        await db.FeeDemands.Where(d => d.StudentId == studentId && DemandEngine.Open.Contains(d.Status) && d.DueDate <= leavingDate)
            .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount), ct) ?? 0;

    /// <summary>Throws if the school requires fee clearance for a TC and dues are outstanding.</summary>
    public async Task EnsureClearedForTcAsync(Guid studentId, DateOnly leavingDate, CancellationToken ct)
    {
        if (!(await settings.GetAsync(ct)).RequireClearanceForTc) return;
        var dues = await DuesUpToAsync(studentId, leavingDate, ct);
        if (dues > 0)
            throw new BusinessRuleException($"Fee dues of ₹{dues:#,##0.##} are outstanding. Collect or waive them (Fees → student account → Leaving settlement) before issuing a transfer certificate.");
    }

    public async Task<SettlementPreview> PreviewAsync(Guid studentId, DateOnly leavingDate, CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var student = await db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == studentId, ct) ?? throw new NotFoundException("Student");
        var open = await db.FeeDemands.AsNoTracking().Where(d => d.StudentId == studentId && DemandEngine.Open.Contains(d.Status)).OrderBy(d => d.DueDate).ToListAsync(ct);
        var dues = open.Where(d => d.DueDate <= leavingDate).Select(Line).ToList();
        var future = open.Where(d => d.DueDate > leavingDate && d.PaidAmount == 0).Select(Line).ToList();

        // Refundable: money paid on dues falling after the leaving date, and on refundable heads (security deposit).
        var refundableHeads = await db.FeeCategories.Where(c => c.IsRefundable).Select(c => c.Id).ToListAsync(ct);
        var candidates = await db.FeeDemands.AsNoTracking().Where(d => d.StudentId == studentId && d.PaidAmount > 0
                && !DemandEngine.Closed.Contains(d.Status) && (d.DueDate > leavingDate || refundableHeads.Contains(d.FeeCategoryId)))
            .Select(d => new { d.Id, d.Description }).ToListAsync(ct);
        var ids = candidates.Select(c => c.Id).ToList();
        var allocs = await db.FeePaymentAllocations.AsNoTracking().Where(a => ids.Contains(a.FeeDemandId))
            .Select(a => new { a.FeeDemandId, a.Amount, PaymentId = a.FeePayment.ReversalOfPaymentId ?? a.FeePaymentId, Cancelled = a.FeePayment.Status == PaymentStatus.Cancelled && a.FeePayment.ReversalOfPaymentId == null })
            .ToListAsync(ct);
        var pending = await db.FeeRefunds.Where(r => r.StudentId == studentId && (r.Status == RefundStatus.Requested || r.Status == RefundStatus.Approved))
            .GroupBy(r => r.FeePaymentId).Select(g => new { g.Key, Amount = g.Sum(r => r.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Amount, ct);
        var receipts = await db.FeeReceipts.Where(r => r.StudentId == studentId).ToDictionaryAsync(r => r.FeePaymentId, r => r.ReceiptNumber, ct);
        var refundables = new List<SettlementRefundable>();
        foreach (var g in allocs.Where(a => !a.Cancelled).GroupBy(a => (a.PaymentId, a.FeeDemandId)))
        {
            var amount = g.Sum(a => a.Amount);
            if (pending.TryGetValue(g.Key.PaymentId, out var reserved)) { var cut = Math.Min(reserved, amount); amount -= cut; pending[g.Key.PaymentId] = reserved - cut; }
            if (amount > 0) refundables.Add(new SettlementRefundable(g.Key.PaymentId, receipts.GetValueOrDefault(g.Key.PaymentId), candidates.First(c => c.Id == g.Key.FeeDemandId).Description, amount, g.Key.FeeDemandId));
        }
        var settled = await db.StudentFeeSettlements.AsNoTracking().Where(s => s.StudentId == studentId).OrderByDescending(s => s.SettledAt).FirstOrDefaultAsync(ct);
        var s = await settings.GetAsync(ct);
        return new SettlementPreview(studentId, StudentService.FullName(student), leavingDate, dues.Sum(d => d.Outstanding), dues, future.Sum(d => d.Outstanding), future,
            refundables.Sum(r => r.Amount), refundables, settled is not null, settled?.SettledAt, s.RequireClearanceForTc && dues.Sum(d => d.Outstanding) > 0);

        static SettlementDemand Line(FeeDemand d) => new(d.Id, d.Description, d.DueDate, d.NetAmount, d.PaidAmount, d.Outstanding);
    }

    /// <summary>Cancels unpaid dues after the leaving date, optionally waives the dues before it, and requests refunds (which still need approval).</summary>
    public async Task<SettlementPreview> SettleAsync(Guid studentId, SettleRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConfigure);
        if (req.WaiveDues) access.Require(P.FeesConcession, "Waiving dues needs the concession permission.");
        if (req.RequestRefunds) access.Require(P.FeesRefundRequest, "Requesting refunds needs the refund permission.");
        var preview = await PreviewAsync(studentId, req.LeavingDate, ct);
        var uid = access.UserId;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var ids = preview.FutureUnpaid.Select(d => d.DemandId).Concat(req.WaiveDues ? preview.Dues.Select(d => d.DemandId) : []).ToList();
            var demands = await db.FeeDemands.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
            foreach (var d in demands.Where(d => preview.FutureUnpaid.Any(f => f.DemandId == d.Id))) engine.Cancel(d, $"left on {req.LeavingDate:dd MMM yyyy}");
            if (req.WaiveDues)
                foreach (var d in demands.Where(d => preview.Dues.Any(f => f.DemandId == d.Id) && d.Outstanding > 0)) engine.Waive(d, d.Outstanding, "Leaving settlement", uid);
            decimal requested = 0;
            if (req.RequestRefunds)
            {
                var deposits = await db.FeeDemands.Where(d => d.StudentId == studentId && d.FeeCategory.IsRefundable).Select(d => d.Id).ToListAsync(ct);
                foreach (var g in preview.Refundables.GroupBy(r => r.PaymentId))
                {
                    var amount = g.Sum(r => r.Amount);
                    await refunds.RequestCoreAsync(new RequestRefundRequest(g.Key, amount, g.All(r => deposits.Contains(r.DemandId)) ? RefundReason.SecurityDeposit : RefundReason.Withdrawal,
                        $"Leaving settlement ({req.LeavingDate:dd MMM yyyy}): {string.Join(", ", g.Select(r => r.Description))}", true), ct);
                    requested += amount;
                }
            }
            var row = new StudentFeeSettlement
            {
                StudentId = studentId, LeavingDate = req.LeavingDate, DuesOutstanding = req.WaiveDues ? 0 : preview.DuesToCollect, CancelledAmount = preview.ToCancel,
                RefundRequested = requested, Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim(), SettledBy = uid, SettledAt = clock.UtcNow
            };
            db.StudentFeeSettlements.Add(row);
            posting.Audit("LEAVING_SETTLEMENT", nameof(Student), studentId, null, new { req.LeavingDate, preview.DuesToCollect, preview.ToCancel, requested, req.WaiveDues });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await PreviewAsync(studentId, req.LeavingDate, ct);
    }
}
