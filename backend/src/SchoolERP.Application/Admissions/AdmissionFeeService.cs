using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

/// <summary>
/// The application fee. Online payment uses the school's own gateway keys (the same Razorpay/Cashfree setup as school fees) through
/// a hosted checkout page; the amount always comes from the application. Verify, the webhook and the status job all settle through
/// <see cref="SettleAsync"/>, which records a payment once. The office can record a counter payment or waive the fee instead.
/// </summary>
public sealed class AdmissionFeeService(IAppDbContext db, GatewayConfigService configs, AdmissionCoreService core, AdmissionTimeline timeline,
    ISecretHasher hasher, IClock clock, PaymentOptions options)
{
    public static string ReceiptNumber(string applicationNumber, int n) => $"AF-{applicationNumber.Replace('/', '-')}{(n > 1 ? $"-{n}" : "")}";

    public async Task<bool> OnlineAvailableAsync(CancellationToken ct) => await configs.ActiveAsync(ct) is not null;

    /// <summary>Starts (or reuses) a checkout for the application's fee and returns a one-time link to the hosted payment page.</summary>
    public async Task<FeeCheckoutStart> StartAsync(AdmissionApplication app, CancellationToken ct)
    {
        if (AdmissionCoreService.FeeSettled(app)) throw new BusinessRuleException("The application fee is already paid.");
        if (!AdmissionMath.IsOpen(app.Status)) throw new BusinessRuleException("This application is closed.");
        var cfg = await configs.ActiveAsync(ct) ?? throw new BusinessRuleException("Online payment isn't available. Please pay the application fee at the school office.");
        var since = clock.UtcNow.AddHours(-1);
        if (await db.AdmissionFeePayments.CountAsync(p => p.AdmissionApplicationId == app.Id && p.CreatedAt > since, ct) >= 10)
            throw new TooManyRequestsException("Too many payment attempts. Please wait a while and try again.");

        var recent = clock.UtcNow.AddMinutes(-20);
        var pay = await db.AdmissionFeePayments.FirstOrDefaultAsync(p => p.AdmissionApplicationId == app.Id && p.Method == AdmissionFeeMethod.Online
            && p.Status == PaymentStatus.Initiated && p.Amount == app.FeeDue && p.Gateway == cfg.Gateway && p.CreatedAt > recent && p.GatewayOrderId != null, ct);
        if (pay is null)
        {
            var form = AdmissionCoreService.FormOf(app);
            var parent = AdmissionCoreService.Primary(form);
            var reference = $"ADM{clock.UtcNow:yyMMdd}{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5))}";
            pay = new AdmissionFeePayment
            {
                AdmissionApplicationId = app.Id, Method = AdmissionFeeMethod.Online, Gateway = cfg.Gateway, Amount = app.FeeDue, MerchantOrderRef = reference,
                IsTestMode = cfg.IsTestMode, Status = PaymentStatus.Initiated
            };
            db.AdmissionFeePayments.Add(pay);
            await db.SaveChangesAsync(ct);
            var baseUrl = options.PublicBaseUrl.TrimEnd('/');
            try
            {
                var order = await configs.Adapter(cfg.Gateway).CreateOrderAsync(configs.Credentials(cfg), new CreateGatewayOrder(reference, app.FeeDue, "INR",
                    $"Application fee {app.ApplicationNumber}", $"A{app.Id:N}"[..20], parent.FullName, app.ApplicantEmail, app.ApplicantMobile,
                    $"{baseUrl}/apply-pay/return/{pay.Id}", baseUrl.StartsWith("https://") ? await configs.WebhookUrlAsync(cfg.Gateway, ct) : null,
                    new Dictionary<string, string> { ["application"] = app.ApplicationNumber, ["admission_fee"] = pay.Id.ToString() }), ct);
                pay.GatewayOrderId = order.GatewayOrderId;
                pay.GatewaySessionId = order.SessionId;
            }
            catch (Exception e) when (e is GatewayException or HttpRequestException or TaskCanceledException)
            {
                pay.Status = PaymentStatus.Failed;
                pay.FailureReason = "The payment service couldn't start the payment.";
                await db.SaveChangesAsync(ct);
                throw new BusinessRuleException($"The payment service couldn't start the payment ({e.Message}). Please try again in a little while.");
            }
        }
        var token = hasher.NewRandomToken(32);
        pay.CheckoutTokenHash = hasher.Hash(token);
        pay.CheckoutTokenExpiresAt = clock.UtcNow.AddMinutes(options.CheckoutLinkMinutes);
        await db.SaveChangesAsync(ct);
        return new FeeCheckoutStart($"{options.PublicBaseUrl.TrimEnd('/')}/apply-pay/{token}", pay.Amount, pay.IsTestMode);
    }

    /// <summary>Finds the payment for a checkout token across schools (the caller then runs in that school's context).</summary>
    public static async Task<(Guid SchoolId, Guid PaymentId)?> ResolveTokenAsync(IAppDbContext db, ISecretHasher hasher, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return null;
        var hash = hasher.Hash(token);
        var p = await db.AdmissionFeePayments.IgnoreQueryFilters().AsNoTracking().Where(x => x.CheckoutTokenHash == hash).Select(x => new { x.SchoolId, x.Id }).FirstOrDefaultAsync(ct);
        return p is null ? null : (p.SchoolId, p.Id);
    }

    /// <summary>What the hosted page shows (the same page as school-fee checkout).</summary>
    public async Task<(HostedCheckout Page, string ApplicationNumber, string SchoolCode)> HostedAsync(Guid paymentId, CancellationToken ct)
    {
        var p = await db.AdmissionFeePayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct) ?? throw new NotFoundException("Payment");
        var cfg = await configs.ForAsync(p.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
        var app = await db.AdmissionApplications.AsNoTracking().FirstAsync(a => a.Id == p.AdmissionApplicationId, ct);
        var parent = AdmissionCoreService.Primary(AdmissionCoreService.FormOf(app));
        var school = await db.Schools.AsNoTracking().Select(s => new { s.Name, s.Code }).FirstAsync(ct);
        var page = new HostedCheckout(p.Id, p.Gateway, school.Name, app.StudentName, $"Application fee · {app.ApplicationNumber}", p.Amount, cfg.KeyId, p.GatewayOrderId ?? "",
            p.GatewaySessionId, p.IsTestMode, cfg.KeyId.StartsWith(GatewayConfigService.SimulatorPrefix), parent.FullName, app.ApplicantEmail, app.ApplicantMobile, p.Status,
            p.ReceiptNumber, p.FailureReason, p.CheckoutTokenExpiresAt is { } e && e < clock.UtcNow && p.Status == PaymentStatus.Initiated);
        return (page, app.ApplicationNumber, school.Code);
    }

    public async Task<TransactionResult> ResultAsync(Guid paymentId, CancellationToken ct)
    {
        var p = await db.AdmissionFeePayments.AsNoTracking().FirstAsync(x => x.Id == paymentId, ct);
        return new TransactionResult(p.Id, p.Status, p.Amount, null, p.ReceiptNumber, p.Status == PaymentStatus.Failed ? p.FailureReason : null, false);
    }

    /// <summary>From the hosted page after checkout: Razorpay's signature is checked against the order we stored, then the gateway is asked.</summary>
    public async Task<TransactionResult> VerifyAsync(Guid paymentId, VerifyRequest req, CancellationToken ct)
    {
        var p = await db.AdmissionFeePayments.AsNoTracking().FirstAsync(x => x.Id == paymentId, ct);
        if (p.Status == PaymentStatus.Success) return await ResultAsync(p.Id, ct);
        string? gatewayPaymentId = null;
        if (p.Gateway == PaymentGateway.Razorpay && !string.IsNullOrWhiteSpace(req.PaymentId))
        {
            var cfg = await configs.ForAsync(p.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
            if (req.OrderId is not null && req.OrderId != p.GatewayOrderId) throw new BusinessRuleException("This payment belongs to a different order.");
            if (!configs.Adapter(p.Gateway).VerifyCheckoutSignature(configs.Credentials(cfg), p.GatewayOrderId ?? "", req.PaymentId!, req.Signature ?? ""))
                throw new BusinessRuleException("The payment could not be verified. If money was taken, it will be confirmed by the bank shortly.");
            gatewayPaymentId = req.PaymentId;
        }
        return await CheckAsync(p.Id, gatewayPaymentId, "verify", ct);
    }

    /// <summary>Asks the gateway where the payment stands and records it if captured.</summary>
    public async Task<TransactionResult> CheckAsync(Guid paymentId, string? gatewayPaymentId, string source, CancellationToken ct)
    {
        var p = await db.AdmissionFeePayments.AsNoTracking().FirstAsync(x => x.Id == paymentId, ct);
        if (p.Status == PaymentStatus.Success || p.GatewayOrderId is null || p.Method != AdmissionFeeMethod.Online) return await ResultAsync(p.Id, ct);
        var cfg = await configs.ForAsync(p.Gateway, ct) ?? throw new BusinessRuleException("Online payment is switched off.");
        GatewayPaymentStatus status;
        try { status = await configs.Adapter(p.Gateway).GetPaymentAsync(configs.Credentials(cfg), p.GatewayOrderId, gatewayPaymentId ?? p.GatewayPaymentId, ct); }
        catch (Exception e) when (e is GatewayException or HttpRequestException or TaskCanceledException)
        {
            return (await ResultAsync(p.Id, ct)) with { Message = $"Couldn't reach {p.Gateway} just now; the payment will be checked again automatically." };
        }
        switch (status.State)
        {
            case GatewayPaymentState.Captured: return await SettleAsync(p.Id, status.PaymentId!, status.Amount ?? p.Amount, source, ct);
            case GatewayPaymentState.Failed: await FailAsync(p.Id, status.Message ?? "Payment failed.", ct); break;
            default:
                if (status.PaymentId is not null)
                {
                    db.ChangeTracker.Clear();
                    var row = await db.AdmissionFeePayments.FirstAsync(x => x.Id == p.Id, ct);
                    if (row.Status == PaymentStatus.Initiated) { row.Status = PaymentStatus.Pending; row.GatewayPaymentId ??= status.PaymentId; }
                    try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { }
                }
                break;
        }
        return await ResultAsync(p.Id, ct);
    }

    private async Task FailAsync(Guid paymentId, string message, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var row = await db.AdmissionFeePayments.FirstAsync(x => x.Id == paymentId, ct);
        if (row.Status is not (PaymentStatus.Initiated or PaymentStatus.Pending)) return;
        row.Status = PaymentStatus.Failed;
        row.FailureReason = message.Length > 280 ? message[..280] : message;
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { }
    }

    /// <summary>
    /// Records a captured payment once. If the fee was already settled another way (paid at the counter meanwhile), the payment is
    /// still recorded, and the timeline says it needs a refund from the gateway dashboard.
    /// </summary>
    public async Task<TransactionResult> SettleAsync(Guid paymentId, string gatewayPaymentId, decimal captured, string source, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            var p = await db.AdmissionFeePayments.FirstAsync(x => x.Id == paymentId, ct);
            if (p.Status == PaymentStatus.Success) return await ResultAsync(p.Id, ct);
            var app = await db.AdmissionApplications.FirstAsync(a => a.Id == p.AdmissionApplicationId, ct);
            var paidBefore = await db.AdmissionFeePayments.CountAsync(x => x.AdmissionApplicationId == app.Id && x.Status == PaymentStatus.Success, ct);
            p.Status = PaymentStatus.Success;
            p.GatewayPaymentId = gatewayPaymentId;
            p.Amount = captured;
            p.PaidAt = clock.UtcNow;
            p.SettledVia = source;
            p.CheckoutTokenExpiresAt = clock.UtcNow;
            p.ReceiptNumber = ReceiptNumber(app.ApplicationNumber, paidBefore + 1);
            var duplicate = AdmissionCoreService.FeeSettled(app);
            if (!duplicate) app.ApplicationFeePaymentId = p.Id;
            timeline.Add(app.Id, "payment", duplicate
                ? $"₹{captured:#,##0.##} paid online again (receipt {p.ReceiptNumber}) after the fee was already settled. Refund it from the {p.Gateway} dashboard."
                : $"Application fee ₹{captured:#,##0.##} paid online. Receipt {p.ReceiptNumber}.", !duplicate, null);
            try
            {
                await db.SaveChangesAsync(ct);
                if (!duplicate)
                {
                    await timeline.MessageAsync(app, "Fee received", $"Application fee of Rs {captured:0.##} received for {app.StudentName} ({app.ApplicationNumber}). Receipt {p.ReceiptNumber}.",
                        $"{app.StudentName} ({app.ApplicationNumber}) का आवेदन शुल्क Rs {captured:0.##} प्राप्त हुआ। रसीद {p.ReceiptNumber}।", ct);
                    await core.NotifyOfficeAsync("ADMISSION_FEE_PAID", "Application fee paid", $"{app.StudentName} ({app.ApplicationNumber}) paid ₹{captured:#,##0.##} online.",
                        "आवेदन शुल्क जमा", $"{app.StudentName} ({app.ApplicationNumber}) ने ₹{captured:#,##0.##} ऑनलाइन जमा किए।", new { applicationId = app.Id, paymentId = p.Id }, ct);
                    await db.SaveChangesAsync(ct);
                }
                return await ResultAsync(p.Id, ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3) { /* someone else settled it or touched the application: re-read */ }
        }
    }

    /// <summary>Gateway webhook for an order that isn't a school-fee order. False when the order isn't an application fee either.</summary>
    public async Task<bool> HandleWebhookAsync(PaymentGateway gateway, string orderId, string? gatewayPaymentId, decimal? amount, bool captured, string? message, CancellationToken ct)
    {
        var p = await db.AdmissionFeePayments.AsNoTracking().FirstOrDefaultAsync(x => x.Gateway == gateway && x.GatewayOrderId == orderId, ct);
        if (p is null) return false;
        if (captured) await SettleAsync(p.Id, gatewayPaymentId!, amount ?? p.Amount, "webhook", ct);
        else await FailAsync(p.Id, message ?? "Payment failed.", ct);
        return true;
    }

    /// <summary>For the payments job: pending online application fees of this school are checked, old unpaid ones closed.</summary>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var cut = now.AddDays(-1);
        var stale = await db.AdmissionFeePayments.Where(p => (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Pending) && p.CreatedAt < cut).ToListAsync(ct);
        foreach (var p in stale) { p.Status = PaymentStatus.Cancelled; p.FailureReason ??= "The payment wasn't completed."; }
        await db.SaveChangesAsync(ct);
        var recent = await db.AdmissionFeePayments.AsNoTracking().Where(p => p.Method == AdmissionFeeMethod.Online && p.GatewayOrderId != null
                && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Pending) && p.CreatedAt < now.AddMinutes(-10))
            .Select(p => p.Id).Take(50).ToListAsync(ct);
        var settled = 0;
        foreach (var id in recent)
            if ((await CheckAsync(id, null, "status-check", ct)).Status == PaymentStatus.Success) settled++;
        return settled;
    }

    // ---------------- Office ----------------

    public async Task RecordCounterAsync(AdmissionApplication app, CounterFeeRequest req, Guid userId, CancellationToken ct)
    {
        if (AdmissionCoreService.FeeSettled(app)) throw new BusinessRuleException(app.FeeWaived ? "The fee is waived for this application." : "The application fee is already paid.");
        if (app.Status is AdmissionStatus.Enrolled or AdmissionStatus.Withdrawn) throw new BusinessRuleException("This application is closed.");
        var paidBefore = await db.AdmissionFeePayments.CountAsync(x => x.AdmissionApplicationId == app.Id && x.Status == PaymentStatus.Success, ct);
        var p = new AdmissionFeePayment
        {
            AdmissionApplicationId = app.Id, Method = AdmissionFeeMethod.Counter, Gateway = PaymentGateway.None, Amount = req.Amount, Status = PaymentStatus.Success,
            MerchantOrderRef = $"CTR{clock.UtcNow:yyMMddHHmmss}{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3))}",
            PaidAt = clock.UtcNow, CounterMode = req.Mode, Reference = AdmissionCoreService.Blank(req.Reference), RecordedBy = userId, SettledVia = "counter",
            ReceiptNumber = ReceiptNumber(app.ApplicationNumber, paidBefore + 1)
        };
        db.AdmissionFeePayments.Add(p);
        app.ApplicationFeePaymentId = p.Id;
        timeline.Add(app.Id, "payment", $"Application fee ₹{req.Amount:#,##0.##} received at the school ({req.Mode}). Receipt {p.ReceiptNumber}.", true, userId);
        await db.SaveChangesAsync(ct);
    }

    public async Task WaiveAsync(AdmissionApplication app, WaiveFeeRequest req, Guid userId, CancellationToken ct)
    {
        if (app.ApplicationFeePaymentId is not null) throw new BusinessRuleException("The fee is already paid.");
        if (app.FeeDue <= 0) throw new BusinessRuleException("There is no application fee on this application.");
        app.FeeWaived = req.Waive;
        timeline.Add(app.Id, "payment", req.Waive ? $"Application fee waived.{(string.IsNullOrWhiteSpace(req.Note) ? "" : " " + req.Note.Trim())}" : "Fee waiver removed.", true, userId);
        await db.SaveChangesAsync(ct);
    }
}
