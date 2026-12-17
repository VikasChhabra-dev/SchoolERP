using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payments;

using P = PermissionCatalog.Codes;

/// <summary>
/// Online fee payments. The amount is always worked out on the server from the dues; the browser or app only ever gets the
/// gateway order (and Razorpay's public key id). A payment is recorded by <see cref="SettleAsync"/>, which the checkout
/// verification, the gateway webhook and the status-check job all call: whichever comes first records it, the rest find it
/// already settled. Money captured for dues that were paid meanwhile is kept as an advance and flagged for review.
/// </summary>
public sealed class OnlinePaymentService(IAppDbContext db, ICurrentUser caller, FeeAccess access, GatewayConfigService configs, DemandEngine engine,
    FeePosting posting, ReceiptWriter receipts, NotificationQueue notices, StudentFeeService fees, RefundService refunds, ISecretHasher hasher, IClock clock,
    PaymentOptions options, AttendanceCalendar calendar, IValidator<ReviewRequest> reviewValidator, Admissions.AdmissionFeeService admissionFees)
{
    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    // ---------------- Parent: options & order ----------------

    private async Task<string?> CannotPayReasonAsync(Guid studentId, CancellationToken ct)
    {
        if (!caller.HasPermission(P.FeesPayOnline)) return "Online payment is for parents.";
        var uid = UserId;
        var mapping = await db.ParentStudentMappings.Where(m => m.StudentId == studentId && m.Parent.UserId == uid).Select(m => (bool?)m.CanPayFees).FirstOrDefaultAsync(ct);
        if (mapping is null) return "You can only pay for your own children.";
        if (mapping == false) return "The school hasn't allowed this login to pay fees for this child.";
        return null;
    }

    public async Task<PayOptions> OptionsAsync(Guid studentId, CancellationToken ct)
    {
        await access.EnsureCanSeeAsync(studentId, ct);
        var cfg = await configs.ActiveAsync(ct);
        var reason = cfg is null ? "The school hasn't switched on online payment yet." : await CannotPayReasonAsync(studentId, ct);
        if (reason is null) await fees.RefreshLateFeesAsync(studentId, ct);   // so the amounts shown are what the order will charge
        var account = await fees.DemandsAsync(studentId, await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct), ct);
        var groups = Groups(account);
        if (groups.Count == 0 && reason is null) reason = "Nothing is due right now.";
        return new PayOptions(cfg is not null, cfg?.Gateway, cfg?.IsTestMode ?? true, reason is null, reason, groups.Sum(g => g.Amount),
            groups.Where(g => g.IsOverdue).Sum(g => g.Amount), groups, await RecentAsync(studentId, ct));
    }

    /// <summary>Open dues grouped by installment (or one-off charge). Overdue groups and the next upcoming one are suggested.</summary>
    private static List<PayableGroup> Groups(IReadOnlyList<DemandView> demands)
    {
        var open = demands.Where(d => d.Outstanding > 0).ToList();
        var groups = open.GroupBy(d => (Title: d.InstallmentName ?? d.Description, d.DueDate)).OrderBy(g => g.Key.DueDate)
            .Select(g => (g.Key, Rows: g.ToList())).ToList();
        var anyOverdue = groups.Any(g => g.Rows.Any(r => r.IsOverdue));
        var nextUpcoming = groups.FirstOrDefault(g => !g.Rows.Any(r => r.IsOverdue)).Key;
        return groups.Select(g => new PayableGroup($"{g.Key.Title}|{g.Key.DueDate:yyyy-MM-dd}", g.Key.Title, g.Key.DueDate, g.Rows.Sum(r => r.Outstanding),
            g.Rows.Any(r => r.IsOverdue), g.Rows.Select(r => r.Id).ToList(),
            g.Rows.Any(r => r.IsOverdue) || (!anyOverdue && g.Key == nextUpcoming))).ToList();
    }

    private async Task<List<MyTransaction>> RecentAsync(Guid studentId, CancellationToken ct) =>
        await db.PaymentTransactions.AsNoTracking().Where(t => t.StudentId == studentId).OrderByDescending(t => t.CreatedAt).Take(10)
            .Select(t => new MyTransaction(t.Id, t.CreatedAt, t.CapturedAmount ?? t.Amount, t.Gateway, t.Status,
                db.FeeReceipts.Where(r => r.Id == t.ReceiptId).Select(r => r.ReceiptNumber).FirstOrDefault(), t.ReceiptId, t.FailureReason)).ToListAsync(ct);

    public async Task<CheckoutStart> CreateOrderAsync(CreateOrderRequest req, CancellationToken ct)
    {
        if (await CannotPayReasonAsync(req.StudentId, ct) is { } why) throw new ForbiddenException(why);
        var cfg = await configs.ActiveAsync(ct) ?? throw new BusinessRuleException("The school hasn't switched on online payment yet.");
        var since = clock.UtcNow.AddHours(-1);
        if (await db.PaymentTransactions.CountAsync(t => t.StudentId == req.StudentId && t.CreatedAt > since, ct) >= 10)
            throw new TooManyRequestsException("Too many payment attempts. Please wait a while and try again.");

        // Late fees up to date, then the amount from the dues themselves.
        await fees.RefreshLateFeesAsync(req.StudentId, ct);
        var account = await fees.DemandsAsync(req.StudentId, await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct), ct);
        var open = account.Where(d => d.Outstanding > 0).ToList();
        List<DemandView> chosen;
        if (req.DemandIds is { Count: > 0 } ids)
        {
            if (ids.Any(id => open.All(d => d.Id != id))) throw new BusinessRuleException("Some of the chosen dues are not outstanding any more. Refresh and try again.");
            chosen = open.Where(d => ids.Contains(d.Id)).ToList();
        }
        else
        {
            var suggested = Groups(account).Where(g => g.SuggestedByDefault).SelectMany(g => g.DemandIds).ToHashSet();
            chosen = open.Where(d => suggested.Contains(d.Id)).ToList();
        }
        var amount = chosen.Sum(d => d.Outstanding);
        if (amount < 1) throw new BusinessRuleException("Nothing is due on the chosen dues.");
        var demandJson = JsonSerializer.Serialize(chosen.Select(d => d.Id).OrderBy(x => x));

        var student = await db.Students.AsNoTracking().FirstAsync(s => s.Id == req.StudentId, ct);
        var payer = await db.Users.AsNoTracking().FirstAsync(u => u.Id == UserId, ct);
        var parentMobile = await db.ParentStudentMappings.Where(m => m.StudentId == req.StudentId && m.Parent.UserId == payer.Id).Select(m => m.Parent.Mobile).FirstOrDefaultAsync(ct);
        var phone = new string((payer.Mobile ?? parentMobile ?? "").Where(char.IsDigit).ToArray());
        if (phone.Length > 10) phone = phone[^10..];
        if (phone.Length != 10) throw new BusinessRuleException("Add a 10-digit mobile number to your profile to pay online.");

        // Reuse a recent unpaid order for the same dues and amount instead of creating a second one.
        var recent = clock.UtcNow.AddMinutes(-20);
        var txn = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.StudentId == req.StudentId && t.InitiatedByUserId == payer.Id && t.Status == PaymentStatus.Initiated
            && t.DemandIdsJson == demandJson && t.Amount == amount && t.Gateway == cfg.Gateway && t.CreatedAt > recent, ct);
        if (txn is null)
        {
            var creds = configs.Credentials(cfg);
            var reference = $"FEE{clock.UtcNow:yyMMdd}{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5))}";   // 10 hex chars
            txn = new PaymentTransaction
            {
                StudentId = req.StudentId, InitiatedByUserId = payer.Id, Gateway = cfg.Gateway, Amount = amount, DemandIdsJson = demandJson, MerchantOrderRef = reference,
                GatewayOrderId = $"pending:{reference}", IsTestMode = cfg.IsTestMode, Status = PaymentStatus.Initiated
            };
            db.PaymentTransactions.Add(txn);
            await db.SaveChangesAsync(ct);
            var baseUrl = options.PublicBaseUrl.TrimEnd('/');
            try
            {
                var order = await configs.Adapter(cfg.Gateway).CreateOrderAsync(creds, new CreateGatewayOrder(reference, amount, "INR",
                    $"Fees for {StudentService.FullName(student)} ({student.AdmissionNumber})", $"P{payer.Id:N}"[..20], payer.FullName, payer.Email, phone,
                    $"{baseUrl}/pay/return/{txn.Id}", baseUrl.StartsWith("https://") ? await configs.WebhookUrlAsync(cfg.Gateway, ct) : null,
                    new Dictionary<string, string> { ["student"] = student.AdmissionNumber, ["txn"] = txn.Id.ToString() }), ct);
                txn.GatewayOrderId = order.GatewayOrderId;
                txn.GatewaySessionId = order.SessionId;
            }
            catch (Exception e) when (e is GatewayException or HttpRequestException or TaskCanceledException)
            {
                txn.Status = PaymentStatus.Failed;
                txn.FailureReason = "The payment service couldn't start the payment.";
                await db.SaveChangesAsync(ct);
                throw new BusinessRuleException($"The payment service couldn't start the payment ({e.Message}). Please try again in a little while.");
            }
        }
        var token = hasher.NewRandomToken(32);
        txn.CheckoutTokenHash = hasher.Hash(token);
        txn.CheckoutTokenExpiresAt = clock.UtcNow.AddMinutes(options.CheckoutLinkMinutes);
        txn.AttemptCount++;
        await db.SaveChangesAsync(ct);
        return new CheckoutStart(txn.Id, txn.Gateway, txn.Amount, $"{options.PublicBaseUrl.TrimEnd('/')}/pay/{token}", txn.CheckoutTokenExpiresAt.Value, txn.IsTestMode);
    }

    // ---------------- Hosted checkout (token, no login) ----------------

    /// <summary>Finds the transaction for a checkout token across schools (the caller then runs in that school's context).</summary>
    public static async Task<(Guid SchoolId, Guid TransactionId)?> ResolveTokenAsync(IAppDbContext db, ISecretHasher hasher, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return null;
        var hash = hasher.Hash(token);
        var t = await db.PaymentTransactions.IgnoreQueryFilters().AsNoTracking().Where(x => x.CheckoutTokenHash == hash).Select(x => new { x.SchoolId, x.Id }).FirstOrDefaultAsync(ct);
        return t is null ? null : (t.SchoolId, t.Id);
    }

    public async Task<HostedCheckout> HostedAsync(Guid txnId, CancellationToken ct)
    {
        var t = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == txnId, ct) ?? throw new NotFoundException("Payment");
        var cfg = await configs.ForAsync(t.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
        var school = await db.Schools.AsNoTracking().Select(s => s.Name).FirstAsync(ct);
        var student = await db.Students.AsNoTracking().FirstAsync(s => s.Id == t.StudentId, ct);
        var payer = await db.Users.AsNoTracking().FirstAsync(u => u.Id == t.InitiatedByUserId, ct);
        var receipt = t.ReceiptId is null ? null : await db.FeeReceipts.Where(r => r.Id == t.ReceiptId).Select(r => r.ReceiptNumber).FirstOrDefaultAsync(ct);
        return new HostedCheckout(t.Id, t.Gateway, school, StudentService.FullName(student), $"School fees · {student.AdmissionNumber}", t.Amount, cfg.KeyId, t.GatewayOrderId,
            t.GatewaySessionId, t.IsTestMode, cfg.KeyId.StartsWith(GatewayConfigService.SimulatorPrefix), payer.FullName, payer.Email, payer.Mobile, t.Status, receipt,
            t.FailureReason, t.CheckoutTokenExpiresAt is { } e && e < clock.UtcNow && t.Status == PaymentStatus.Initiated);
    }

    // ---------------- Verify / status ----------------

    private async Task<PaymentTransaction> OwnTransactionAsync(Guid txnId, CancellationToken ct)
    {
        var t = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == txnId, ct) ?? throw new NotFoundException("Payment");
        if (t.InitiatedByUserId != UserId && !access.IsOffice) throw new ForbiddenException();
        return t;
    }

    public async Task<TransactionResult> VerifyAsync(VerifyRequest req, CancellationToken ct) => await VerifyCoreAsync(await OwnTransactionAsync(req.TransactionId, ct), req, ct);

    /// <summary>From the hosted page (authorised by the checkout token, resolved by the controller).</summary>
    public async Task<TransactionResult> VerifyHostedAsync(Guid txnId, VerifyRequest req, CancellationToken ct) =>
        await VerifyCoreAsync(await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == txnId, ct), req, ct);

    private async Task<TransactionResult> VerifyCoreAsync(PaymentTransaction t, VerifyRequest req, CancellationToken ct)
    {
        if (t.Status == PaymentStatus.Success) return await ResultAsync(t.Id, ct);
        var cfg = await configs.ForAsync(t.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
        var creds = configs.Credentials(cfg);
        var gw = configs.Adapter(t.Gateway);
        string? paymentId = null;
        if (t.Gateway == PaymentGateway.Razorpay && !string.IsNullOrWhiteSpace(req.PaymentId))
        {
            // Signature over the order id we stored, never the one the browser sent.
            if (req.OrderId is not null && req.OrderId != t.GatewayOrderId) throw new BusinessRuleException("This payment belongs to a different order.");
            if (!gw.VerifyCheckoutSignature(creds, t.GatewayOrderId, req.PaymentId!, req.Signature ?? ""))
                throw new BusinessRuleException("The payment could not be verified. If money was taken, it will be confirmed by the bank shortly.");
            paymentId = req.PaymentId;
        }
        return await CheckCoreAsync(t, paymentId, "verify", ct);
    }

    /// <summary>Asks the gateway where the payment stands and records it if captured (office "check status", the job, verify).</summary>
    public async Task<TransactionResult> CheckStatusAsync(Guid txnId, CancellationToken ct) => await CheckCoreAsync(await OwnTransactionAsync(txnId, ct), null, "status-check", ct);

    /// <summary>For the background job: check one transaction (no caller checks; runs in the school's system context).</summary>
    public async Task<TransactionResult> CheckForJobAsync(Guid txnId, CancellationToken ct) =>
        await CheckCoreAsync(await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == txnId, ct), null, "status-check", ct);

    /// <summary>Unpaid checkouts older than a day are closed so they stop being checked.</summary>
    public async Task<int> ExpireStaleAsync(CancellationToken ct)
    {
        var cut = clock.UtcNow.AddDays(-1);
        var stale = await db.PaymentTransactions.Where(t => (t.Status == PaymentStatus.Initiated || t.Status == PaymentStatus.Pending) && t.CreatedAt < cut).ToListAsync(ct);
        foreach (var t in stale) { t.Status = PaymentStatus.Cancelled; t.FailureReason ??= "The payment wasn't completed."; }
        await db.SaveChangesAsync(ct);
        return stale.Count;
    }

    internal async Task<TransactionResult> CheckCoreAsync(PaymentTransaction t, string? paymentId, string source, CancellationToken ct)
    {
        if (t.Status == PaymentStatus.Success) return await ResultAsync(t.Id, ct);
        if (t.GatewayOrderId.StartsWith("pending:")) return await ResultAsync(t.Id, ct);
        var cfg = await configs.ForAsync(t.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
        GatewayPaymentStatus status;
        try { status = await configs.Adapter(t.Gateway).GetPaymentAsync(configs.Credentials(cfg), t.GatewayOrderId, paymentId ?? t.GatewayPaymentId, ct); }
        catch (Exception e) when (e is GatewayException or HttpRequestException or TaskCanceledException)
        {
            await TouchAsync(t.Id, null, ct);
            return (await ResultAsync(t.Id, ct)) with { Message = $"Couldn't reach {t.Gateway} just now; the payment will be checked again automatically." };
        }
        switch (status.State)
        {
            case GatewayPaymentState.Captured:
                return await SettleAsync(t.Id, status.PaymentId!, status.Amount ?? t.Amount, source, ct);
            case GatewayPaymentState.Failed:
                await MarkFailedAsync(t.Id, status.PaymentId, status.Message ?? "Payment failed.", ct);
                return await ResultAsync(t.Id, ct);
            default:
                await TouchAsync(t.Id, PaymentStatus.Pending, ct, status.PaymentId);
                return await ResultAsync(t.Id, ct);
        }
    }

    private async Task TouchAsync(Guid txnId, PaymentStatus? status, CancellationToken ct, string? paymentId = null)
    {
        db.ChangeTracker.Clear();
        var t = await db.PaymentTransactions.FirstAsync(x => x.Id == txnId, ct);
        t.LastCheckedAt = clock.UtcNow;
        if (status is { } s && t.Status is PaymentStatus.Initiated or PaymentStatus.Pending && paymentId is not null) { t.Status = s; t.GatewayPaymentId ??= paymentId; }
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { }
    }

    private async Task MarkFailedAsync(Guid txnId, string? paymentId, string message, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var t = await db.PaymentTransactions.FirstAsync(x => x.Id == txnId, ct);
        if (t.Status is not (PaymentStatus.Initiated or PaymentStatus.Pending)) return;
        t.Status = PaymentStatus.Failed;
        t.FailureReason = message.Length > 280 ? message[..280] : message;
        t.LastCheckedAt = clock.UtcNow;
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { }
    }

    public async Task<TransactionResult> ResultAsync(Guid txnId, CancellationToken ct)
    {
        var t = await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == txnId, ct);
        var number = t.ReceiptId is null ? null : await db.FeeReceipts.Where(r => r.Id == t.ReceiptId).Select(r => r.ReceiptNumber).FirstOrDefaultAsync(ct);
        return new TransactionResult(t.Id, t.Status, t.CapturedAmount ?? t.Amount, t.ReceiptId, number, t.Status == PaymentStatus.Failed ? t.FailureReason : t.ReviewNote, t.NeedsReview);
    }

    // ---------------- Settlement (single code path) ----------------

    /// <summary>
    /// Records a captured payment exactly once: payment, allocations to the order's dues (still open), ledger credit, receipt,
    /// notice, all in one transaction. A second call (webhook after verify, or the other way round) returns the first result.
    /// </summary>
    public async Task<TransactionResult> SettleAsync(Guid txnId, string gatewayPaymentId, decimal captured, string source, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var strategy = db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    var t = await db.PaymentTransactions.FirstAsync(x => x.Id == txnId, ct);
                    if (t.Status == PaymentStatus.Success) return;
                    var demandIds = JsonSerializer.Deserialize<List<Guid>>(t.DemandIdsJson) ?? [];
                    var headOrder = await db.FeeCategories.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.DisplayOrder, ct);
                    var demands = (await db.FeeDemands.Where(d => demandIds.Contains(d.Id) && DemandEngine.Open.Contains(d.Status)).ToListAsync(ct))
                        .OrderBy(d => d.DueDate).ThenBy(d => headOrder.GetValueOrDefault(d.FeeCategoryId, 999)).ToList();
                    var mode = t.Gateway == PaymentGateway.Cashfree ? PaymentMode.Cashfree : PaymentMode.Razorpay;
                    var payment = new FeePayment
                    {
                        StudentId = t.StudentId, Amount = captured, Mode = mode, Status = PaymentStatus.Success, PaidAt = clock.UtcNow, InstrumentNumber = gatewayPaymentId,
                        PaymentTransactionId = t.Id, IdempotencyKey = $"{t.Gateway}:{gatewayPaymentId}", Remarks = t.IsTestMode ? "Test-mode payment" : null
                    };
                    db.FeePayments.Add(payment);
                    var heads = await db.FeeCategories.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name, ct);
                    var instIds = demands.Where(d => d.FeeInstallmentId != null).Select(d => d.FeeInstallmentId!.Value).ToList();
                    var instNames = await db.FeeInstallments.AsNoTracking().Where(i => instIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Name, ct);
                    var lines = new List<ReceiptLine>();
                    var left = captured;
                    foreach (var d in demands)
                    {
                        if (left <= 0) break;
                        var take = Math.Min(left, d.Outstanding);
                        if (take <= 0) continue;
                        db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = payment.Id, FeeDemandId = d.Id, Amount = take });
                        d.PaidAmount += take;
                        d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
                        lines.Add(new ReceiptLine(heads.GetValueOrDefault(d.FeeCategoryId, "Fee"), d.Description, d.FeeInstallmentId is { } iid ? instNames.GetValueOrDefault(iid) : null, take));
                        posting.Credit(t.StudentId, d.AcademicSessionId, LedgerEntryType.Payment, take, nameof(FeePayment), payment.Id, $"Online payment ({t.Gateway})");
                        left -= take;
                    }
                    if (left > 0)
                    {
                        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => s.Id).FirstAsync(ct);
                        posting.Credit(t.StudentId, session, LedgerEntryType.Payment, left, nameof(FeePayment), payment.Id, $"Online payment ({t.Gateway}) held as advance: dues already paid");
                        lines.Add(new ReceiptLine("Advance", "Advance (dues already paid; held for review)", null, left));
                        t.NeedsReview = true;
                        t.ReviewNote = $"₹{left:#,##0.##} was paid for dues already settled and is held as an advance. Refund it or apply it to other dues.";
                    }
                    if (captured != t.Amount) t.ReviewNote = (t.ReviewNote is null ? "" : t.ReviewNote + " ") + $"The gateway captured ₹{captured:#,##0.##} for an order of ₹{t.Amount:#,##0.##}.";
                    if (captured != t.Amount) t.NeedsReview = true;
                    var receipt = await receipts.NewAsync(t.StudentId, payment, lines, $"Online · {t.Gateway}", ct);
                    t.Status = PaymentStatus.Success; t.GatewayPaymentId = gatewayPaymentId; t.CapturedAmount = captured; t.VerifiedAt = clock.UtcNow; t.SettledVia = source;
                    t.FeePaymentId = payment.Id; t.ReceiptId = receipt.Id; t.FailureReason = null; t.CheckoutTokenExpiresAt = clock.UtcNow.AddMinutes(15);
                    var studentName = await db.Students.Where(s => s.Id == t.StudentId).Select(s => s.FirstName).FirstAsync(ct);
                    await notices.AddAsync(await notices.StudentAndParentUsersAsync([t.StudentId], ct), new Notice("PAYMENT_RECEIVED",
                        "Fee payment received", $"₹{captured:#,##0.##} received for {studentName}. Receipt {receipt.ReceiptNumber}.",
                        "शुल्क भुगतान प्राप्त", $"{studentName} के लिए ₹{captured:#,##0.##} प्राप्त हुए। रसीद {receipt.ReceiptNumber}।",
                        new { transactionId = t.Id, receiptId = receipt.Id }), ct);
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                });
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 4) { }
            catch (DbUpdateException) when (attempt < 4)
            {
                // The other path recorded it first (unique payment per transaction / gateway payment id): use that result.
                db.ChangeTracker.Clear();
                if (await db.PaymentTransactions.AnyAsync(x => x.Id == txnId && x.Status == PaymentStatus.Success, ct)) break;
            }
        }
        return await ResultAsync(txnId, ct);
    }

    // ---------------- Webhooks ----------------

    /// <summary>Verifies, stores (once per event) and acts on a gateway webhook for the current school. Returns false for a bad signature.</summary>
    public async Task<bool> HandleWebhookAsync(PaymentGateway gateway, string rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var cfg = await configs.ForAsync(gateway, ct);
        if (cfg is null) return false;
        var ev = configs.Adapter(gateway).ParseWebhook(configs.Credentials(cfg), rawBody, headers);
        var schoolId = cfg.SchoolId;
        var row = new PaymentGatewayEvent
        {
            SchoolId = schoolId, Gateway = gateway, EventId = ev.EventId.Length > 120 ? ev.EventId[..120] : ev.EventId, EventType = ev.EventType.Length > 80 ? ev.EventType[..80] : ev.EventType,
            PayloadJson = rawBody.Length > 200_000 ? rawBody[..200_000] : rawBody, SignatureValid = ev.SignatureValid, ReceivedAt = clock.UtcNow
        };
        if (!ev.SignatureValid)
        {
            row.EventId = $"invalid:{Guid.NewGuid():N}";
            db.PaymentGatewayEvents.Add(row);
            await db.SaveChangesAsync(ct);
            return false;
        }
        if (await db.PaymentGatewayEvents.AnyAsync(e => e.SchoolId == schoolId && e.Gateway == gateway && e.EventId == row.EventId, ct)) return true;   // retry of an event we have
        db.PaymentGatewayEvents.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return true; }   // same event arriving twice at once

        string? error = null;
        try
        {
            switch (ev.Kind)
            {
                case WebhookKind.PaymentCaptured or WebhookKind.PaymentFailed when ev.OrderId is not null:
                {
                    var t = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(x => x.Gateway == gateway && x.GatewayOrderId == ev.OrderId, ct);
                    if (t is null)
                    {
                        // Not a school-fee order: it may be an admission application fee.
                        if (!await admissionFees.HandleWebhookAsync(gateway, ev.OrderId, ev.PaymentId, ev.Amount, ev.Kind == WebhookKind.PaymentCaptured, ev.Message, ct))
                            error = "No payment for this order.";
                        break;
                    }
                    if (ev.Kind == WebhookKind.PaymentCaptured) await SettleAsync(t.Id, ev.PaymentId!, ev.Amount ?? t.Amount, "webhook", ct);
                    else await MarkFailedAsync(t.Id, ev.PaymentId, ev.Message ?? "Payment failed.", ct);
                    break;
                }
                case WebhookKind.RefundProcessed or WebhookKind.RefundFailed when ev.RefundId is not null:
                    if (!await refunds.ApplyGatewayStatusAsync(ev.RefundId, ev.Kind == WebhookKind.RefundProcessed ? GatewayRefundState.Processed : GatewayRefundState.Failed, ev.Message, ct))
                        error = "No refund with this id.";
                    break;
            }
        }
        catch (Exception e) when (e is AppException or DbUpdateException) { error = e.Message; }
        db.ChangeTracker.Clear();
        var stored = await db.PaymentGatewayEvents.FirstAsync(e => e.Id == row.Id, ct);
        stored.ProcessedAt = clock.UtcNow;
        stored.ProcessingError = error;
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ---------------- Office ----------------

    /// <summary>Money on a payment not allocated to any due (advance), after refunds and reversals.</summary>
    public static async Task<Dictionary<Guid, decimal>> UnallocatedAsync(IAppDbContext db, IReadOnlyCollection<Guid> paymentIds, CancellationToken ct)
    {
        var money = await db.FeePayments.AsNoTracking().Where(p => paymentIds.Contains(p.Id) || (p.ReversalOfPaymentId != null && paymentIds.Contains(p.ReversalOfPaymentId.Value)))
            .Select(p => new { Key = p.ReversalOfPaymentId ?? p.Id, p.Id, p.Amount }).ToListAsync(ct);
        var ids = money.Select(m => m.Id).ToList();
        var alloc = await db.FeePaymentAllocations.AsNoTracking().Where(a => ids.Contains(a.FeePaymentId)).Select(a => new { a.FeePaymentId, a.Amount }).ToListAsync(ct);
        return paymentIds.ToDictionary(id => id, id =>
        {
            var mine = money.Where(m => m.Key == id).ToList();
            return mine.Sum(m => m.Amount) - alloc.Where(a => mine.Any(m => m.Id == a.FeePaymentId)).Sum(a => a.Amount);
        });
    }

    public async Task<PagedResult<TransactionListItem>> TransactionsAsync(TransactionQuery q, CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var tz = await calendar.TimeZoneAsync(ct);
        var query = db.PaymentTransactions.AsNoTracking().Where(t => !t.GatewayOrderId.StartsWith("pending:") || t.Status == PaymentStatus.Failed);
        if (q.Status is { } st) query = query.Where(t => t.Status == st);
        if (q.NeedsReview is { } nr) query = query.Where(t => t.NeedsReview == nr);
        if (q.From is { } f) { var u = TimeZoneInfo.ConvertTimeToUtc(f.ToDateTime(TimeOnly.MinValue), tz); query = query.Where(t => t.CreatedAt >= u); }
        if (q.To is { } to) { var u = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz); query = query.Where(t => t.CreatedAt < u); }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(t => t.MerchantOrderRef.ToLower().Contains(s) || t.GatewayOrderId.ToLower().Contains(s) || (t.GatewayPaymentId != null && t.GatewayPaymentId.ToLower().Contains(s))
                || db.Students.Any(x => x.Id == t.StudentId && (x.AdmissionNumber.ToLower().Contains(s) || (x.FirstName + " " + (x.LastName ?? "")).ToLower().Contains(s))));
        }
        var total = await query.CountAsync(ct);
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 200);
        var rows = await query.OrderByDescending(t => t.CreatedAt).Skip((page - 1) * size).Take(size).Select(t => new
        {
            t, St = db.Students.Where(s => s.Id == t.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
            Cls = db.StudentEnrollments.Where(e => e.StudentId == t.StudentId).OrderByDescending(e => e.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault(),
            Receipt = db.FeeReceipts.Where(r => r.Id == t.ReceiptId).Select(r => r.ReceiptNumber).FirstOrDefault(),
            By = db.Users.Where(u => u.Id == t.InitiatedByUserId).Select(u => u.FullName).FirstOrDefault()
        }).ToListAsync(ct);
        var unalloc = await UnallocatedAsync(db, rows.Where(r => r.t.FeePaymentId != null).Select(r => r.t.FeePaymentId!.Value).ToList(), ct);
        return new PagedResult<TransactionListItem>(rows.Select(r => new TransactionListItem(r.t.Id, r.t.CreatedAt, r.t.StudentId,
            string.IsNullOrWhiteSpace(r.St.LastName) ? r.St.FirstName : $"{r.St.FirstName} {r.St.LastName}", r.St.AdmissionNumber, r.Cls, r.t.Gateway, r.t.MerchantOrderRef,
            r.t.GatewayOrderId, r.t.GatewayPaymentId, r.t.Amount, r.t.CapturedAmount, r.t.Status, r.t.SettledVia, r.Receipt, r.t.ReceiptId, r.t.FailureReason, r.t.NeedsReview,
            r.t.ReviewNote, r.t.FeePaymentId is { } pid ? unalloc.GetValueOrDefault(pid) : 0, r.t.IsTestMode, r.By)).ToList(), page, size, total);
    }

    /// <summary>Resolves a flagged payment: apply the advance to the student's open dues, request a refund of it, or dismiss the flag.</summary>
    public async Task<TransactionListItem> ReviewAsync(Guid txnId, ReviewRequest req, CancellationToken ct)
    {
        await reviewValidator.ValidateAndThrowAsync(req, ct);
        var t = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == txnId, ct) ?? throw new NotFoundException("Payment");
        if (!t.NeedsReview) throw new BusinessRuleException("This payment isn't waiting for review.");
        var advance = t.FeePaymentId is { } pid ? (await UnallocatedAsync(db, [pid], ct))[pid] : 0;
        switch (req.Action)
        {
            case "apply":
                access.Require(P.FeesCollect, "Applying an advance needs the collect permission.");
                if (advance <= 0) throw new BusinessRuleException("There's no advance left on this payment.");
                await ApplyAdvanceAsync(t, advance, req.Note.Trim(), ct);
                break;
            case "refund":
                access.Require(P.FeesRefundRequest);
                if (advance <= 0) throw new BusinessRuleException("There's no advance left on this payment.");
                await refunds.RequestAsync(new RequestRefundRequest(t.FeePaymentId!.Value, advance, RefundReason.Advance, req.Note.Trim(), false), ct);
                break;
            default:
                if (!access.IsOffice) throw new ForbiddenException();
                break;
        }
        var row = await db.PaymentTransactions.FirstAsync(x => x.Id == txnId, ct);
        row.NeedsReview = false; row.ReviewedBy = UserId; row.ReviewedAt = clock.UtcNow;
        row.ReviewNote = $"{row.ReviewNote} — {req.Action}: {req.Note.Trim()}".Trim();
        if (row.ReviewNote.Length > 300) row.ReviewNote = row.ReviewNote[..300];
        posting.Audit("ONLINE_PAYMENT_REVIEWED", nameof(PaymentTransaction), t.Id, null, new { req.Action, req.Note, advance });
        await db.SaveChangesAsync(ct);
        return (await TransactionsAsync(new TransactionQuery { Search = t.MerchantOrderRef }, ct)).Items.First();
    }

    private async Task ApplyAdvanceAsync(PaymentTransaction t, decimal advance, string note, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var open = (await db.FeeDemands.Where(d => d.StudentId == t.StudentId && DemandEngine.Open.Contains(d.Status)).ToListAsync(ct)).OrderBy(d => d.DueDate).ToList();
            if (open.Sum(d => d.Outstanding) <= 0) throw new BusinessRuleException("Nothing is due for this student, so the advance can't be applied. Refund it instead.");
            var plan = FeeMath.Allocate(Math.Min(advance, open.Sum(d => d.Outstanding)), open.Select((d, i) => new FeeMath.OpenDemand(d.Id, d.Outstanding, d.DueDate, i)).ToList());
            foreach (var (demandId, amount) in plan)
            {
                var d = open.First(x => x.Id == demandId);
                db.FeePaymentAllocations.Add(new FeePaymentAllocation { FeePaymentId = t.FeePaymentId!.Value, FeeDemandId = d.Id, Amount = amount });
                d.PaidAmount += amount;
                d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
            }
            posting.Audit("ADVANCE_APPLIED", nameof(FeePayment), t.FeePaymentId!.Value, null, new { applied = plan.Sum(p => p.Amount), note });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
    }

    public async Task<IReadOnlyList<MyTransaction>> MineAsync(Guid studentId, CancellationToken ct)
    {
        await access.EnsureCanSeeAsync(studentId, ct);
        return await RecentAsync(studentId, ct);
    }

    public async Task<OnlineSummary> SummaryAsync(CancellationToken ct)
    {
        if (!access.IsOffice) throw new ForbiddenException();
        var today = await calendar.TodayAsync(ct);
        var tz = await calendar.TimeZoneAsync(ct);
        var d0 = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), tz);
        var m0 = TimeZoneInfo.ConvertTimeToUtc(new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue), tz);
        var settledCut = clock.UtcNow.AddDays(-3);
        var success = db.PaymentTransactions.Where(t => t.Status == PaymentStatus.Success);
        return new OnlineSummary(
            await success.Where(t => t.VerifiedAt >= d0).SumAsync(t => (decimal?)(t.CapturedAmount ?? t.Amount), ct) ?? 0,
            await success.CountAsync(t => t.VerifiedAt >= d0, ct),
            await success.Where(t => t.VerifiedAt >= m0).SumAsync(t => (decimal?)(t.CapturedAmount ?? t.Amount), ct) ?? 0,
            await db.PaymentTransactions.CountAsync(t => t.Status == PaymentStatus.Pending || (t.Status == PaymentStatus.Initiated && t.AttemptCount > 0 && !t.GatewayOrderId.StartsWith("pending:") && t.CreatedAt > settledCut), ct),
            await db.PaymentTransactions.CountAsync(t => t.Status == PaymentStatus.Failed && t.CreatedAt >= d0, ct),
            await db.PaymentTransactions.CountAsync(t => t.NeedsReview, ct),
            await db.BankReconciliations.CountAsync(r => r.Status == ReconciliationStatus.Mismatch || r.Status == ReconciliationStatus.Unmatched, ct),
            await success.CountAsync(t => t.VerifiedAt < settledCut && !db.BankReconciliations.Any(r => r.Gateway == t.Gateway && r.GatewayPaymentId == t.GatewayPaymentId), ct),
            await configs.ActiveAsync(ct) is not null);
    }
}
