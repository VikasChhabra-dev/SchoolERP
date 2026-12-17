using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payments;

/// <summary>Public base URL of the API, used for webhook, return and hosted checkout links.</summary>
public sealed class PaymentOptions
{
    public string PublicBaseUrl { get; set; } = "http://localhost:5080";
    public bool SimulatorEnabled { get; set; }
    public int CheckoutLinkMinutes { get; set; } = 30;
}

/// <summary>
/// Per-school Razorpay / Cashfree credentials. Secrets are encrypted at rest, written only (never returned), and decrypted only
/// on the server when calling the gateway. Simulator keys ("sim_…") work only where the development simulator is switched on.
/// </summary>
public sealed class GatewayConfigService(IAppDbContext db, ICurrentUser caller, ISecretProtector protector, IEnumerable<IPaymentGateway> gateways,
    PaymentOptions options, IClock clock, IValidator<SaveGatewayConfigRequest> validator)
{
    public static readonly PaymentGateway[] Supported = [PaymentGateway.Razorpay, PaymentGateway.Cashfree];
    public const string SimulatorPrefix = "sim_";

    public IPaymentGateway Adapter(PaymentGateway g) => gateways.FirstOrDefault(x => x.Kind == g) ?? throw new BusinessRuleException($"{g} isn't available.");

    private void Require()
    {
        if (!caller.HasPermission(PermissionCatalog.Codes.GatewayManage)) throw new ForbiddenException("Payment gateways need the gateway permission.");
    }

    public async Task<string> WebhookUrlAsync(PaymentGateway g, CancellationToken ct)
    {
        var code = await db.Schools.Select(s => s.Code).FirstAsync(ct);
        return $"{options.PublicBaseUrl.TrimEnd('/')}/api/v1/payments/webhooks/{g.ToString().ToLowerInvariant()}/{code}";
    }

    public async Task<IReadOnlyList<GatewayConfigView>> ListAsync(CancellationToken ct)
    {
        Require();
        var rows = await db.PaymentGatewayConfigs.AsNoTracking().ToListAsync(ct);
        var list = new List<GatewayConfigView>();
        foreach (var g in Supported)
        {
            var r = rows.FirstOrDefault(x => x.Gateway == g);
            list.Add(new GatewayConfigView(g, r is not null, r?.IsEnabled ?? false, r?.IsDefault ?? false, r?.IsTestMode ?? true, r?.KeyId, r?.SecretHint,
                !string.IsNullOrEmpty(r?.EncryptedWebhookSecret), await WebhookUrlAsync(g, ct), r?.LastTestedAt, r?.LastTestResult,
                r?.KeyId?.StartsWith(SimulatorPrefix) == true));
        }
        return list;
    }

    public async Task<IReadOnlyList<GatewayConfigView>> SaveAsync(PaymentGateway g, SaveGatewayConfigRequest req, CancellationToken ct)
    {
        Require();
        if (!Supported.Contains(g)) throw new NotFoundException("Gateway");
        await validator.ValidateAndThrowAsync(req, ct);
        var sim = req.KeyId.StartsWith(SimulatorPrefix);
        if (sim && !options.SimulatorEnabled) throw new BusinessRuleException("Simulator keys only work on a development server.");
        if (sim && !req.IsTestMode) throw new BusinessRuleException("Simulator keys can only be used in test mode.");
        if (g == PaymentGateway.Razorpay && !sim && req.KeyId.StartsWith("rzp_") && req.IsTestMode != req.KeyId.StartsWith("rzp_test_"))
            throw new BusinessRuleException(req.IsTestMode ? "Test mode needs a test key (rzp_test_…)." : "Live mode needs a live key (rzp_live_…).");

        var row = await db.PaymentGatewayConfigs.FirstOrDefaultAsync(x => x.Gateway == g, ct);
        var isNew = row is null;
        if (isNew && string.IsNullOrWhiteSpace(req.Secret)) throw new BusinessRuleException("Enter the secret key.");
        if (g == PaymentGateway.Razorpay && string.IsNullOrWhiteSpace(req.WebhookSecret) && string.IsNullOrEmpty(row?.EncryptedWebhookSecret))
            throw new BusinessRuleException("Enter the webhook secret you set in the Razorpay dashboard.");
        if (row is null) db.PaymentGatewayConfigs.Add(row = new PaymentGatewayConfig { Gateway = g, EncryptedSecret = "", EncryptedWebhookSecret = "" });
        if (row.KeyId != req.KeyId.Trim() && !isNew && string.IsNullOrWhiteSpace(req.Secret))
            throw new BusinessRuleException("A new key ID needs its secret too.");
        row.KeyId = req.KeyId.Trim();
        row.IsTestMode = req.IsTestMode;
        row.IsEnabled = req.IsEnabled;
        if (!string.IsNullOrWhiteSpace(req.Secret))
        {
            row.EncryptedSecret = protector.Protect(req.Secret.Trim());
            row.SecretHint = req.Secret.Trim()[^Math.Min(4, req.Secret.Trim().Length)..];
            row.LastTestResult = null; row.LastTestedAt = null;
        }
        if (!string.IsNullOrWhiteSpace(req.WebhookSecret)) row.EncryptedWebhookSecret = protector.Protect(req.WebhookSecret.Trim());

        var others = await db.PaymentGatewayConfigs.Where(x => x.Gateway != g).ToListAsync(ct);
        if (req.IsDefault || (row.IsEnabled && !others.Any(o => o.IsEnabled && o.IsDefault))) { row.IsDefault = row.IsEnabled; foreach (var o in others) o.IsDefault = false; }
        else row.IsDefault = false;
        if (!row.IsEnabled && others.FirstOrDefault(o => o.IsEnabled) is { } next && !others.Any(o => o.IsDefault)) next.IsDefault = true;
        await db.SaveChangesAsync(ct);
        return await ListAsync(ct);
    }

    public async Task<IReadOnlyList<GatewayConfigView>> TestAsync(PaymentGateway g, CancellationToken ct)
    {
        Require();
        var row = await db.PaymentGatewayConfigs.FirstOrDefaultAsync(x => x.Gateway == g, ct) ?? throw new BusinessRuleException("Save the keys first.");
        try
        {
            await Adapter(g).TestAsync(Credentials(row), ct);
            row.LastTestResult = "OK";
        }
        catch (GatewayException e) { row.LastTestResult = e.Message.Length > 280 ? e.Message[..280] : e.Message; }
        catch (HttpRequestException e) { row.LastTestResult = $"Couldn't reach {g}: {e.Message}"; }
        catch (TaskCanceledException) { row.LastTestResult = $"{g} didn't answer in time."; }
        row.LastTestedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return await ListAsync(ct);
    }

    public GatewayCredentials Credentials(PaymentGatewayConfig row)
    {
        var sim = row.KeyId.StartsWith(SimulatorPrefix);
        if (sim && !options.SimulatorEnabled) throw new BusinessRuleException("Simulator keys only work on a development server.");
        return new GatewayCredentials(row.KeyId, protector.Unprotect(row.EncryptedSecret),
            string.IsNullOrEmpty(row.EncryptedWebhookSecret) ? "" : protector.Unprotect(row.EncryptedWebhookSecret), row.IsTestMode, sim);
    }

    /// <summary>The gateway to use for a new payment: the enabled default.</summary>
    public async Task<PaymentGatewayConfig?> ActiveAsync(CancellationToken ct) =>
        await db.PaymentGatewayConfigs.AsNoTracking().Where(x => x.IsEnabled).OrderByDescending(x => x.IsDefault).FirstOrDefaultAsync(ct);

    public async Task<PaymentGatewayConfig?> ForAsync(PaymentGateway g, CancellationToken ct) =>
        await db.PaymentGatewayConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.Gateway == g, ct);
}
