using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Messaging;

internal static class Json
{
    public static StringContent Body(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");
    public static async Task<JsonNode?> ReadAsync(HttpResponseMessage r, CancellationToken ct)
    {
        var text = await r.Content.ReadAsStringAsync(ct);
        try { return JsonNode.Parse(text); } catch (JsonException) { return null; }
    }
    /// <summary>4xx other than 408/429 won't succeed on retry (bad number, bad template, bad key).</summary>
    public static bool Permanent(HttpStatusCode code) => (int)code is >= 400 and < 500 and not 408 and not 429;
}

/// <summary>
/// MSG91 (India; DLT-registered templates). Notices use the Flow API with one variable holding the text; OTPs use the
/// OTP API when an OTP template is set. Docs: https://docs.msg91.com
/// </summary>
public sealed class Msg91SmsProvider(IHttpClientFactory http) : IChannelProvider
{
    public NotificationChannel Channel => NotificationChannel.Sms;
    public string Provider => "msg91";

    public async Task<SendResult> SendAsync(ChannelCredentials c, OutgoingMessage m, CancellationToken ct)
    {
        var client = http.CreateClient(c.Simulator ? "msg91-sim" : "msg91");
        HttpRequestMessage req;
        if (m.Kind == "otp" && c.Settings.TryGetValue("otpTemplateId", out var otpTemplate))
            req = new HttpRequestMessage(HttpMethod.Post, $"https://control.msg91.com/api/v5/otp?template_id={Uri.EscapeDataString(otpTemplate)}&mobile={m.To}&otp={m.Otp}");
        else
        {
            var variable = c.Settings.GetValueOrDefault("variable", "var");
            var text = m.Kind == "otp" ? $"{m.Otp} is your login code. It expires in 10 minutes. Do not share it." : m.Body;
            var recipient = new Dictionary<string, string> { ["mobiles"] = m.To, [variable] = text };
            req = new HttpRequestMessage(HttpMethod.Post, "https://control.msg91.com/api/v5/flow")
            {
                Content = Json.Body(new { template_id = c.Settings.GetValueOrDefault("templateId"), short_url = "0", recipients = new[] { recipient } })
            };
        }
        req.Headers.Add("authkey", c.Secret);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await client.SendAsync(req, ct);
        var json = await Json.ReadAsync(res, ct);
        var type = json?["type"]?.GetValue<string>();
        if (res.IsSuccessStatusCode && type == "success")
            return new SendResult(true, json?["request_id"]?.ToString() ?? json?["message"]?.ToString(), null);
        var msg = json?["message"]?.ToString() ?? $"MSG91 returned {(int)res.StatusCode}";
        return new SendResult(false, null, $"MSG91: {msg}", Json.Permanent(res.StatusCode) || type == "error");
    }
}

/// <summary>Meta WhatsApp Cloud API with an approved template taking two body parameters (title, text).</summary>
public sealed class MetaWhatsAppProvider(IHttpClientFactory http) : IChannelProvider
{
    public NotificationChannel Channel => NotificationChannel.WhatsApp;
    public string Provider => "meta-whatsapp";

    public async Task<SendResult> SendAsync(ChannelCredentials c, OutgoingMessage m, CancellationToken ct)
    {
        var client = http.CreateClient(c.Simulator ? "whatsapp-sim" : "whatsapp");
        var template = m.Kind == "otp" && c.Settings.TryGetValue("otpTemplateName", out var otpT) ? otpT : c.Settings.GetValueOrDefault("templateName") ?? "school_notice";
        var language = m.Language == "hi" && c.Settings.ContainsKey("hindi") ? "hi" : c.Settings.GetValueOrDefault("language", "en");
        object[] parameters = m.Kind == "otp" && c.Settings.ContainsKey("otpTemplateName")
            ? [new { type = "text", text = m.Otp }]
            : [new { type = "text", text = Trim(m.Title, 60) }, new { type = "text", text = Trim(m.Kind == "otp" ? $"{m.Otp} is your login code." : m.Body, 900) }];
        var body = new
        {
            messaging_product = "whatsapp", to = m.To, type = "template",
            template = new { name = template, language = new { code = language }, components = new[] { new { type = "body", parameters } } }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://graph.facebook.com/v21.0/{c.SenderId}/messages") { Content = Json.Body(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Secret);
        using var res = await client.SendAsync(req, ct);
        var json = await Json.ReadAsync(res, ct);
        if (res.IsSuccessStatusCode && json?["messages"]?[0]?["id"]?.ToString() is { } id) return new SendResult(true, id, null);
        var msg = json?["error"]?["message"]?.ToString() ?? $"WhatsApp returned {(int)res.StatusCode}";
        return new SendResult(false, null, $"WhatsApp: {msg}", Json.Permanent(res.StatusCode));
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}

/// <summary>SMTP email (any provider: Gmail/Workspace, Zoho, Amazon SES, SendGrid SMTP...). Host "simulator" writes .eml files instead.</summary>
public sealed class SmtpEmailProvider(IConfiguration config) : IChannelProvider
{
    public NotificationChannel Channel => NotificationChannel.Email;
    public string Provider => "smtp";

    public async Task<SendResult> SendAsync(ChannelCredentials c, OutgoingMessage m, CancellationToken ct)
    {
        using var message = new MailMessage
        {
            From = new MailAddress(c.SenderId!, c.Settings.GetValueOrDefault("fromName") ?? c.SenderId),
            Subject = m.Kind == "otp" ? "Your login code" : m.Title,
            Body = m.Kind == "otp" ? $"Your login code is {m.Otp}. It expires in 10 minutes. If you didn't ask for it, ignore this email." : m.Body,
            BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8,
        };
        message.To.Add(m.To);
        var html = $"<div style=\"font-family:Arial,sans-serif;font-size:15px;color:#0f172a\"><h2 style=\"color:#1d4ed8\">{WebUtility.HtmlEncode(message.Subject)}</h2>"
                   + $"<p style=\"white-space:pre-line\">{WebUtility.HtmlEncode(message.Body)}</p>"
                   + $"<p style=\"color:#64748b;font-size:12px\">Sent by {WebUtility.HtmlEncode(c.Settings.GetValueOrDefault("fromName") ?? "your school")} through the school app.</p></div>";
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html"));
        var id = $"<{Guid.NewGuid():N}@schoolerp>";
        message.Headers.Add("Message-ID", id);

        using var smtp = new SmtpClient();
        if (c.Simulator)
        {
            var dir = Path.GetFullPath(config["Notifications:Simulator:OutboxPath"] ?? Path.Combine("storage", "outbox"));
            Directory.CreateDirectory(dir);
            smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            smtp.PickupDirectoryLocation = dir;
        }
        else
        {
            smtp.Host = c.Settings["host"];
            smtp.Port = int.TryParse(c.Settings.GetValueOrDefault("port"), out var p) ? p : 587;
            smtp.EnableSsl = !string.Equals(c.Settings.GetValueOrDefault("tls"), "none", StringComparison.OrdinalIgnoreCase);
            smtp.Credentials = new NetworkCredential(c.Username ?? c.SenderId, c.Secret);
            smtp.Timeout = 20_000;
        }
        try
        {
            await smtp.SendMailAsync(message, ct);
            return new SendResult(true, id, null);
        }
        catch (SmtpFailedRecipientException e) { return new SendResult(false, null, $"Email: {e.Message}", true); }
        catch (SmtpException e) { return new SendResult(false, null, $"Email: {e.Message}", e.StatusCode is SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.MailboxNameNotAllowed); }
    }
}

/// <summary>
/// Expo push service (delivers through FCM on Android and APNs on iOS with the credentials stored in the Expo project).
/// Optional access token from configuration (Notifications:Push:ExpoAccessToken). Docs: https://docs.expo.dev/push-notifications/sending-notifications/
/// </summary>
public sealed class ExpoPushSender(IHttpClientFactory http, IConfiguration config) : IPushSender
{
    private readonly bool _simulate = config.GetValue("Notifications:Simulator:Enabled", false);
    public bool Configured => config.GetValue("Notifications:Push:Enabled", true);
    private HttpClient Client() => http.CreateClient(_simulate ? "expo-sim" : "expo");

    private HttpRequestMessage Request(string path, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"https://exp.host/--/api/v2/push/{path}") { Content = Json.Body(body) };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (config["Notifications:Push:ExpoAccessToken"] is { Length: > 0 } token) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    public async Task<IReadOnlyList<PushTicket>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct)
    {
        var tickets = new List<PushTicket>();
        foreach (var chunk in messages.Chunk(100))
        {
            var body = chunk.Select(m => new { to = m.Token, title = m.Title, body = m.Body, sound = "default", channelId = "default", priority = "high",
                data = m.DataJson is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(m.DataJson) }).ToArray();
            using var res = await Client().SendAsync(Request("send", body), ct);
            var json = await Json.ReadAsync(res, ct);
            if (!res.IsSuccessStatusCode || json?["data"] is not JsonArray data)
            {
                var err = json?["errors"]?[0]?["message"]?.ToString() ?? $"Expo returned {(int)res.StatusCode}";
                tickets.AddRange(chunk.Select(m => new PushTicket(m.Token, false, null, err, false)));
                continue;
            }
            for (var i = 0; i < chunk.Length; i++)
            {
                var t = i < data.Count ? data[i] : null;
                var ok = t?["status"]?.ToString() == "ok";
                var error = t?["details"]?["error"]?.ToString();
                tickets.Add(new PushTicket(chunk[i].Token, ok, t?["id"]?.ToString(), ok ? null : t?["message"]?.ToString() ?? error, error == "DeviceNotRegistered"));
            }
        }
        return tickets;
    }

    public async Task<IReadOnlyList<PushReceipt>> ReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken ct)
    {
        var list = new List<PushReceipt>();
        foreach (var chunk in ticketIds.Chunk(300))
        {
            using var res = await Client().SendAsync(Request("getReceipts", new { ids = chunk }), ct);
            var json = await Json.ReadAsync(res, ct);
            if (json?["data"] is not JsonObject data) continue;
            foreach (var (id, r) in data)
            {
                var ok = r?["status"]?.ToString() == "ok";
                var error = r?["details"]?["error"]?.ToString();
                list.Add(new PushReceipt(id, ok, ok ? null : r?["message"]?.ToString() ?? error, error == "DeviceNotRegistered"));
            }
        }
        return list;
    }
}

/// <summary>
/// Sends login codes by SMS (mobile) or email through the school's own provider when one is switched on. In Development
/// (Notifications:LogOtps) the code is also written to the server log; elsewhere a failure is logged without the code.
/// </summary>
public sealed class ChannelOtpSender(IServiceProvider services, IConfiguration config, ILogger<ChannelOtpSender> log) : IOtpSender
{
    public async Task SendAsync(Guid? schoolId, string destination, string code, string purpose, CancellationToken ct)
    {
        var masked = destination.Length > 4 ? new string('*', destination.Length - 4) + destination[^4..] : "****";
        var sent = false;
        if (schoolId is { } school)
        {
            using var scope = services.CreateScopeForSchool(school);
            var channels = scope.Get<ChannelConfigService>();
            var isEmail = destination.Contains('@');
            var to = isEmail ? destination : NotificationRouting.MobileForProvider(destination);
            if (to is not null && await channels.EnabledAsync(isEmail ? NotificationChannel.Email : NotificationChannel.Sms, ct) is { } cfg)
            {
                var r = await channels.SendAsync(cfg, new OutgoingMessage(to, "Login code", "", "en", "otp", code), ct);
                sent = r.Ok;
                if (!r.Ok) log.LogWarning("OTP to {Destination} not sent: {Error}", masked, r.Error);
            }
        }
        // The code itself is only ever logged where Notifications:LogOtps is on (Development).
        if (config.GetValue("Notifications:LogOtps", false)) log.LogWarning("DEV OTP for {Destination} ({Purpose}): {Code}", masked, purpose, code);
        else if (!sent) log.LogError("Login code for {Destination} could not be sent: no SMS/email provider is switched on for this school.", masked);
    }
}
