using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SchoolERP.Infrastructure.Messaging;

/// <summary>
/// Development stand-in for MSG91, the WhatsApp Cloud API and the Expo push service, so the real adapters run end to end
/// without network access. Rules: mobile numbers ending 0000 are rejected as invalid; push tokens containing "Invalid"
/// are rejected as no longer registered at send time, and those containing "Gone" pass at send time but fail the receipt.
/// </summary>
public sealed class MessagingSimulatorStore
{
    public sealed record Sent(string Channel, string To, string Text, DateTime At, string Id);
    private readonly ConcurrentQueue<Sent> _sent = new();
    private readonly ConcurrentDictionary<string, string> _tickets = new();   // ticket → token
    public IReadOnlyList<Sent> All => _sent.ToArray();
    public bool FailNext { get; set; }   // next request answers 503 (tests of retries)

    public void Record(Sent s) => _sent.Enqueue(s);
    public string Ticket(string token) { var id = $"sim-ticket-{Guid.NewGuid():N}"; _tickets[id] = token; return id; }
    public string? TokenOf(string ticket) => _tickets.TryGetValue(ticket, out var t) ? t : null;
}

public sealed class MessagingSimulatorHandler(MessagingSimulatorStore store) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (store.FailNext) { store.FailNext = false; return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"message\":\"Simulated outage\"}") }; }
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try { if (body.Length > 0) json = JsonNode.Parse(body); } catch (JsonException) { }
        return path switch
        {
            "/api/v5/flow" => Msg91Flow(request, json),
            "/api/v5/otp" => Msg91Otp(request),
            _ when path.EndsWith("/messages") && request.RequestUri.Host == "graph.facebook.com" => WhatsApp(request, json),
            "/--/api/v2/push/send" => ExpoSend(json),
            "/--/api/v2/push/getReceipts" => ExpoReceipts(json),
            _ => Reply(HttpStatusCode.NotFound, new { message = $"Simulator has no {path}" }),
        };
    }

    private static HttpResponseMessage Reply(HttpStatusCode code, object body) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static bool BadKey(HttpRequestMessage r) => !r.Headers.TryGetValues("authkey", out var v) || v.First().Length < 6;

    private HttpResponseMessage Msg91Flow(HttpRequestMessage r, JsonNode? json)
    {
        if (BadKey(r)) return Reply(HttpStatusCode.Unauthorized, new { type = "error", message = "Authentication failure" });
        var rec = json?["recipients"]?[0];
        var to = rec?["mobiles"]?.ToString() ?? "";
        if (to.EndsWith("0000")) return Reply(HttpStatusCode.BadRequest, new { type = "error", message = "Invalid mobile number" });
        var text = rec?.AsObject().Where(kv => kv.Key != "mobiles").Select(kv => kv.Value?.ToString()).FirstOrDefault() ?? "";
        var id = $"sim-msg91-{Guid.NewGuid():N}"[..24];
        store.Record(new MessagingSimulatorStore.Sent("sms", to, text, DateTime.UtcNow, id));
        return Reply(HttpStatusCode.OK, new { type = "success", message = id });
    }

    private HttpResponseMessage Msg91Otp(HttpRequestMessage r)
    {
        if (BadKey(r)) return Reply(HttpStatusCode.Unauthorized, new { type = "error", message = "Authentication failure" });
        var q = System.Web.HttpUtility.ParseQueryString(r.RequestUri!.Query);
        var id = $"sim-otp-{Guid.NewGuid():N}"[..22];
        store.Record(new MessagingSimulatorStore.Sent("sms", q["mobile"] ?? "", $"OTP {q["otp"]}", DateTime.UtcNow, id));
        return Reply(HttpStatusCode.OK, new { type = "success", request_id = id });
    }

    private HttpResponseMessage WhatsApp(HttpRequestMessage r, JsonNode? json)
    {
        if (r.Headers.Authorization?.Parameter is not { Length: > 5 }) return Reply(HttpStatusCode.Unauthorized, new { error = new { message = "Invalid OAuth access token.", code = 190 } });
        var to = json?["to"]?.ToString() ?? "";
        if (to.EndsWith("0000")) return Reply(HttpStatusCode.BadRequest, new { error = new { message = "Recipient phone number not in allowed list", code = 131030 } });
        var parameters = json?["template"]?["components"]?[0]?["parameters"]?.AsArray().Select(p => p?["text"]?.ToString()) ?? [];
        var id = $"wamid.SIM{Guid.NewGuid():N}";
        store.Record(new MessagingSimulatorStore.Sent("whatsapp", to, string.Join(" | ", parameters), DateTime.UtcNow, id));
        return Reply(HttpStatusCode.OK, new { messaging_product = "whatsapp", messages = new[] { new { id } } });
    }

    private HttpResponseMessage ExpoSend(JsonNode? json)
    {
        var items = json as JsonArray ?? [];
        var data = items.Select(m =>
        {
            var token = m?["to"]?.ToString() ?? "";
            if (token.Contains("Invalid"))
                return (object)new { status = "error", message = $"\"{token}\" is not a registered push notification recipient", details = new { error = "DeviceNotRegistered" } };
            store.Record(new MessagingSimulatorStore.Sent("push", token, $"{m?["title"]}: {m?["body"]}", DateTime.UtcNow, ""));
            return new { status = "ok", id = store.Ticket(token) };
        }).ToArray();
        return Reply(HttpStatusCode.OK, new { data });
    }

    private HttpResponseMessage ExpoReceipts(JsonNode? json)
    {
        var ids = json?["ids"]?.AsArray().Select(i => i?.ToString() ?? "") ?? [];
        var data = new Dictionary<string, object>();
        foreach (var id in ids)
        {
            var token = store.TokenOf(id);
            if (token is null) continue;
            data[id] = token.Contains("Gone") ? new { status = "error", message = "The device cannot receive push notifications anymore", details = new { error = "DeviceNotRegistered" } }
                : new { status = "ok" };
        }
        return Reply(HttpStatusCode.OK, new { data });
    }
}
