using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

// ---------------- Delivery abstractions (implemented in Infrastructure) ----------------

public sealed record ChannelCredentials(NotificationChannel Channel, string Provider, string? SenderId, string? Username, string Secret,
    IReadOnlyDictionary<string, string> Settings, bool Simulator);

/// <summary>Kind: notice | otp | test. Language: en | hi (for WhatsApp templates and OTP text).</summary>
public sealed record OutgoingMessage(string To, string Title, string Body, string Language, string Kind, string? Otp = null);

public sealed record SendResult(bool Ok, string? ProviderId, string? Error, bool Permanent = false);

public interface IChannelProvider
{
    NotificationChannel Channel { get; }
    string Provider { get; }
    Task<SendResult> SendAsync(ChannelCredentials c, OutgoingMessage m, CancellationToken ct);
}

public sealed record PushMessage(string Token, string Title, string Body, string? DataJson);
public sealed record PushTicket(string Token, bool Ok, string? TicketId, string? Error, bool DeviceGone);
public sealed record PushReceipt(string TicketId, bool Ok, string? Error, bool DeviceGone);

/// <summary>Platform push service (Expo, which delivers through FCM and APNs). Not per school.</summary>
public interface IPushSender
{
    bool Configured { get; }
    Task<IReadOnlyList<PushTicket>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct);
    Task<IReadOnlyList<PushReceipt>> ReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken ct);
}

public sealed class MessagingOptions
{
    public bool SimulatorEnabled { get; set; }
}

// ---------------- Settings ----------------

public sealed class NotificationSettingsService(IAppDbContext db)
{
    public const string Key = "notifications";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private NotificationSettings? _cached;

    public async Task<NotificationSettings> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        var s = row is null ? NotificationSettings.Default : JsonSerializer.Deserialize<NotificationSettings>(row.Value, Json) ?? NotificationSettings.Default;
        // Categories added later get their defaults.
        var rules = NotificationSettings.Categories.ToDictionary(c => c, c => s.Rules.TryGetValue(c, out var r) ? r : NotificationSettings.Default.Rules[c]);
        return _cached = s with { Rules = rules };
    }

    public async Task<NotificationSettings> SaveAsync(NotificationSettings s, CancellationToken ct)
    {
        var clean = s with
        {
            Rules = NotificationSettings.Categories.ToDictionary(c => c, c => s.Rules.TryGetValue(c, out var r) ? r : NotificationSettings.Default.Rules[c]),
            QuietFrom = string.IsNullOrWhiteSpace(s.QuietFrom) ? null : s.QuietFrom, QuietTo = string.IsNullOrWhiteSpace(s.QuietTo) ? null : s.QuietTo,
            SmsSignature = string.IsNullOrWhiteSpace(s.SmsSignature) ? null : s.SmsSignature.Trim()
        };
        if ((clean.QuietFrom is null) != (clean.QuietTo is null)) throw new BusinessRuleException("Give both the start and the end of quiet hours, or neither.");
        var json = JsonSerializer.Serialize(clean, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json }); else row.Value = json;
        await db.SaveChangesAsync(ct);
        return _cached = clean;
    }
}

/// <summary>Per-school SMS, email and WhatsApp providers. Secrets are encrypted and write-only.</summary>
public sealed class ChannelConfigService(IAppDbContext db, ISecretProtector protector, IEnumerable<IChannelProvider> providers, MessagingOptions options, IPushSender push)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly NotificationChannel[] External = [NotificationChannel.Sms, NotificationChannel.Email, NotificationChannel.WhatsApp];
    private Dictionary<NotificationChannel, MessagingChannelConfig?>? _cache;

    public IReadOnlyList<string> ProvidersFor(NotificationChannel c) => providers.Where(p => p.Channel == c).Select(p => p.Provider).ToList();

    public async Task<IReadOnlyList<ChannelConfigView>> ListAsync(CancellationToken ct)
    {
        var rows = await db.MessagingChannelConfigs.AsNoTracking().ToListAsync(ct);
        return External.Select(c => View(c, rows.FirstOrDefault(r => r.Channel == c))).ToList();
    }

    public bool PushConfigured => push.Configured;

    private ChannelConfigView View(NotificationChannel c, MessagingChannelConfig? r) => new(c, r is not null, r?.IsEnabled ?? false, r?.Provider, r?.SenderId, r?.Username, r?.SecretHint,
        r is null ? new Dictionary<string, string>() : Settings(r), r?.LastTestedAt, r?.LastTestResult, r is not null && IsSim(r), ProvidersFor(c));

    private static Dictionary<string, string> Settings(MessagingChannelConfig r) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(r.SettingsJson, Json) ?? [];

    private static bool IsSim(MessagingChannelConfig r) =>
        r.Provider == "smtp" ? string.Equals(Settings(r).GetValueOrDefault("host"), "simulator", StringComparison.OrdinalIgnoreCase) : (r.SenderId?.StartsWith("sim_") ?? false);

    public async Task<IReadOnlyList<ChannelConfigView>> SaveAsync(NotificationChannel channel, SaveChannelConfigRequest req, CancellationToken ct)
    {
        if (!External.Contains(channel)) throw new BusinessRuleException("Choose SMS, email or WhatsApp.");
        if (!ProvidersFor(channel).Contains(req.Provider)) throw new BusinessRuleException($"Unknown provider for {channel}.");
        var settings = (req.Settings ?? new Dictionary<string, string>()).Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim());
        var row = await db.MessagingChannelConfigs.FirstOrDefaultAsync(r => r.Channel == channel, ct);
        if (row is null && string.IsNullOrWhiteSpace(req.Secret)) throw new BusinessRuleException(channel == NotificationChannel.Email ? "Enter the SMTP password." : "Enter the key or access token.");

        // Provider-specific checks.
        switch (req.Provider)
        {
            case "msg91":
                if (string.IsNullOrWhiteSpace(req.SenderId) || req.SenderId.Length is < 3 or > 11)
                    throw new BusinessRuleException("The SMS sender ID (DLT header) has 3 to 11 characters, e.g. DEMOSC.");
                if (!settings.ContainsKey("templateId")) throw new BusinessRuleException("Enter the MSG91 flow template ID registered on DLT for school notices.");
                break;
            case "smtp":
                if (!settings.ContainsKey("host")) throw new BusinessRuleException("Enter the SMTP server.");
                if (!int.TryParse(settings.GetValueOrDefault("port", "587"), out var port) || port is < 1 or > 65535) throw new BusinessRuleException("The SMTP port is a number, usually 587.");
                if (string.IsNullOrWhiteSpace(req.SenderId) || !req.SenderId.Contains('@')) throw new BusinessRuleException("Enter the address emails come from.");
                break;
            case "meta-whatsapp":
                if (string.IsNullOrWhiteSpace(req.SenderId) || !req.SenderId.All(char.IsDigit) && !req.SenderId.StartsWith("sim_"))
                    throw new BusinessRuleException("Enter the WhatsApp phone number ID from Meta Business (digits).");
                if (!settings.ContainsKey("templateName")) throw new BusinessRuleException("Enter the approved WhatsApp template name for school notices.");
                break;
        }
        var simulated = req.Provider == "smtp" ? string.Equals(settings.GetValueOrDefault("host"), "simulator", StringComparison.OrdinalIgnoreCase) : req.SenderId?.StartsWith("sim_") ?? false;
        if (simulated && !options.SimulatorEnabled) throw new BusinessRuleException("Simulator settings only work on a development server.");

        if (row is null) { row = new MessagingChannelConfig { Channel = channel }; db.MessagingChannelConfigs.Add(row); }
        row.Provider = req.Provider; row.IsEnabled = req.IsEnabled; row.SenderId = req.SenderId?.Trim(); row.Username = string.IsNullOrWhiteSpace(req.Username) ? null : req.Username.Trim();
        row.SettingsJson = JsonSerializer.Serialize(settings, Json);
        if (!string.IsNullOrWhiteSpace(req.Secret))
        {
            row.EncryptedSecret = protector.Protect(req.Secret.Trim());
            row.SecretHint = req.Secret.Trim().Length >= 4 ? req.Secret.Trim()[^4..] : "****";
        }
        await db.SaveChangesAsync(ct);
        _cache = null;
        return await ListAsync(ct);
    }

    /// <summary>Sends a test message through the saved settings to the number or address given.</summary>
    public async Task<IReadOnlyList<ChannelConfigView>> TestAsync(NotificationChannel channel, string to, CancellationToken ct)
    {
        var schoolName = await db.Schools.Select(x => x.Name).FirstOrDefaultAsync(ct) ?? "your school";
        var row = await db.MessagingChannelConfigs.FirstOrDefaultAsync(r => r.Channel == channel, ct) ?? throw new BusinessRuleException("Save the settings first.");
        var dest = channel == NotificationChannel.Email ? (to.Contains('@') ? to.Trim() : null) : NotificationRouting.MobileForProvider(to);
        if (dest is null) throw new BusinessRuleException(channel == NotificationChannel.Email ? "Enter an email address." : "Enter a 10-digit Indian mobile number.");
        var result = await SendAsync(row, new OutgoingMessage(dest, $"Test from {schoolName}", "If you received this, school notifications on this channel are working.", "en", "test"), ct);
        row.LastTestedAt = DateTime.UtcNow;
        row.LastTestResult = result.Ok ? $"OK · sent to {Mask(dest)}" : $"Failed: {result.Error}";
        await db.SaveChangesAsync(ct);
        return await ListAsync(ct);
    }

    private static string Mask(string d) => d.Contains('@') ? d[..Math.Min(2, d.IndexOf('@'))] + "…" + d[d.IndexOf('@')..] : "…" + d[^4..];

    public async Task<MessagingChannelConfig?> EnabledAsync(NotificationChannel channel, CancellationToken ct)
    {
        _cache ??= (await db.MessagingChannelConfigs.AsNoTracking().ToListAsync(ct)).ToDictionary(r => r.Channel, r => (MessagingChannelConfig?)r);
        return _cache.GetValueOrDefault(channel) is { IsEnabled: true } r ? r : null;
    }

    public ChannelCredentials Credentials(MessagingChannelConfig r) =>
        new(r.Channel, r.Provider, r.SenderId, r.Username, string.IsNullOrEmpty(r.EncryptedSecret) ? "" : protector.Unprotect(r.EncryptedSecret), Settings(r), IsSim(r));

    public async Task<SendResult> SendAsync(MessagingChannelConfig r, OutgoingMessage m, CancellationToken ct)
    {
        var provider = providers.FirstOrDefault(p => p.Channel == r.Channel && p.Provider == r.Provider);
        if (provider is null) return new SendResult(false, null, $"No {r.Provider} provider.", true);
        try { return await provider.SendAsync(Credentials(r), m, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Net.Mail.SmtpException or IOException)
        {
            return new SendResult(false, null, e.Message.Length > 300 ? e.Message[..300] : e.Message);
        }
    }
}

