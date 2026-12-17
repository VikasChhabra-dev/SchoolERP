using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Payments;

/// <summary>Gateway secrets encrypted with ASP.NET Data Protection (keys live outside the database).</summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _p = provider.CreateProtector("SchoolERP.PaymentGatewaySecrets.v1");
    public string Protect(string plain) => _p.Protect(plain);
    public string Unprotect(string cipher) => _p.Unprotect(cipher);
}

internal static class Http
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<JsonNode> ReadAsync(HttpResponseMessage res, string gateway, CancellationToken ct)
    {
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonNode? node = null;
        try { node = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text); } catch (JsonException) { }
        if (res.IsSuccessStatusCode) return node ?? new JsonObject();
        var message = node?["error"]?["description"]?.GetValue<string>() ?? node?["message"]?.GetValue<string>() ?? res.ReasonPhrase ?? "Error";
        throw new GatewayException(res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? $"{gateway} rejected the keys ({message})." : $"{gateway}: {message}");
    }

    public static string? Str(JsonNode? n) => n is null ? null : n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
    public static decimal? Num(JsonNode? n) => n is null ? null : n.GetValueKind() == JsonValueKind.Number ? n.GetValue<decimal>() : decimal.TryParse(Str(n), out var d) ? d : null;
    public static string Header(IReadOnlyDictionary<string, string> h, string name) =>
        h.FirstOrDefault(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value ?? "";
}

/// <summary>
/// Razorpay Orders API (amounts in paise, basic auth with key id and secret). Checkout signature and webhook signature as
/// documented by Razorpay; an authorised payment is captured so the money is actually collected.
/// </summary>
public sealed class RazorpayGateway(IHttpClientFactory http) : IPaymentGateway
{
    public PaymentGateway Kind => PaymentGateway.Razorpay;
    private const string Base = "https://api.razorpay.com/v1/";

    private HttpClient Client(GatewayCredentials c)
    {
        var client = http.CreateClient(c.UseSimulator ? "razorpay-sim" : "razorpay");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.KeyId}:{c.Secret}")));
        return client;
    }

    private static long Paise(decimal rupees) => (long)Math.Round(rupees * 100, MidpointRounding.AwayFromZero);

    public async Task<GatewayOrder> CreateOrderAsync(GatewayCredentials c, CreateGatewayOrder o, CancellationToken ct)
    {
        var body = new { amount = Paise(o.Amount), currency = o.Currency, receipt = o.MerchantRef, notes = o.Notes.Append(new("reference", o.MerchantRef)).ToDictionary() };
        var res = await Client(c).PostAsJsonAsync(Base + "orders", body, Http.Json, ct);
        var node = await Http.ReadAsync(res, "Razorpay", ct);
        return new GatewayOrder(Http.Str(node["id"]) ?? throw new GatewayException("Razorpay returned no order id."), null);
    }

    public async Task<GatewayPaymentStatus> GetPaymentAsync(GatewayCredentials c, string orderId, string? paymentId, CancellationToken ct)
    {
        var client = Client(c);
        JsonNode? p;
        if (paymentId is not null)
        {
            p = await Http.ReadAsync(await client.GetAsync(Base + $"payments/{Uri.EscapeDataString(paymentId)}", ct), "Razorpay", ct);
            if (Http.Str(p["order_id"]) != orderId) throw new GatewayException("That payment belongs to a different order.");
        }
        else
        {
            var list = await Http.ReadAsync(await client.GetAsync(Base + $"orders/{Uri.EscapeDataString(orderId)}/payments", ct), "Razorpay", ct);
            var items = list["items"]?.AsArray().Where(x => x is not null).ToList() ?? [];
            p = items.FirstOrDefault(x => Http.Str(x!["status"]) is "captured" or "refunded")
                ?? items.FirstOrDefault(x => Http.Str(x!["status"]) == "authorized")
                ?? items.FirstOrDefault(x => Http.Str(x!["status"]) is "created")
                ?? items.FirstOrDefault();
            if (p is null) return new GatewayPaymentStatus(GatewayPaymentState.Pending, null, null, "Not paid yet.");
        }
        var id = Http.Str(p["id"]);
        var status = Http.Str(p["status"]);
        var amount = (Http.Num(p["amount"]) ?? 0) / 100m;
        if (status == "authorized")
        {
            var cap = await client.PostAsJsonAsync(Base + $"payments/{id}/capture", new { amount = Paise(amount), currency = Http.Str(p["currency"]) ?? "INR" }, Http.Json, ct);
            p = await Http.ReadAsync(cap, "Razorpay", ct);
            status = Http.Str(p["status"]);
        }
        return status switch
        {
            "captured" or "refunded" => new GatewayPaymentStatus(GatewayPaymentState.Captured, id, amount, null),
            "failed" => new GatewayPaymentStatus(GatewayPaymentState.Failed, id, amount, Http.Str(p["error_description"]) ?? "Payment failed."),
            _ => new GatewayPaymentStatus(GatewayPaymentState.Pending, id, amount, status)
        };
    }

    public bool VerifyCheckoutSignature(GatewayCredentials c, string orderId, string paymentId, string signature) =>
        GatewaySignatures.Same(GatewaySignatures.RazorpayPayment(orderId, paymentId, c.Secret), signature);

    public WebhookEvent ParseWebhook(GatewayCredentials c, string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        var valid = !string.IsNullOrEmpty(c.WebhookSecret) && GatewaySignatures.Same(GatewaySignatures.RazorpayWebhook(rawBody, c.WebhookSecret), Http.Header(headers, "X-Razorpay-Signature"));
        var eventId = Http.Header(headers, "x-razorpay-event-id");
        if (string.IsNullOrEmpty(eventId)) eventId = "body:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody)));
        JsonNode? root = null;
        try { root = JsonNode.Parse(rawBody); } catch (JsonException) { }
        var type = Http.Str(root?["event"]) ?? "unknown";
        if (!valid || root is null) return new WebhookEvent(valid && root is not null, eventId, type, WebhookKind.Other, null, null, null, null, null);
        var payment = root["payload"]?["payment"]?["entity"];
        var refund = root["payload"]?["refund"]?["entity"];
        return type switch
        {
            "payment.captured" or "order.paid" => new WebhookEvent(true, eventId, type, WebhookKind.PaymentCaptured, Http.Str(payment?["order_id"]) ?? Http.Str(root["payload"]?["order"]?["entity"]?["id"]),
                Http.Str(payment?["id"]), (Http.Num(payment?["amount"]) ?? 0) / 100m, null, null),
            "payment.failed" => new WebhookEvent(true, eventId, type, WebhookKind.PaymentFailed, Http.Str(payment?["order_id"]), Http.Str(payment?["id"]),
                (Http.Num(payment?["amount"]) ?? 0) / 100m, null, Http.Str(payment?["error_description"])),
            "refund.processed" => new WebhookEvent(true, eventId, type, WebhookKind.RefundProcessed, null, Http.Str(refund?["payment_id"]), (Http.Num(refund?["amount"]) ?? 0) / 100m, Http.Str(refund?["id"]), null),
            "refund.failed" => new WebhookEvent(true, eventId, type, WebhookKind.RefundFailed, null, Http.Str(refund?["payment_id"]), (Http.Num(refund?["amount"]) ?? 0) / 100m, Http.Str(refund?["id"]), "Refund failed at Razorpay."),
            _ => new WebhookEvent(true, eventId, type, WebhookKind.Other, null, null, null, null, null)
        };
    }

    private static GatewayRefund Refund(JsonNode r) => new(Http.Str(r["id"]) ?? "", Http.Str(r["status"]) switch
    {
        "processed" => GatewayRefundState.Processed, "failed" => GatewayRefundState.Failed, _ => GatewayRefundState.Pending
    }, (Http.Num(r["amount"]) ?? 0) / 100m, Http.Str(r["status"]));

    public async Task<GatewayRefund> RefundAsync(GatewayCredentials c, string orderId, string paymentId, decimal amount, string refundRef, string note, CancellationToken ct)
    {
        var res = await Client(c).PostAsJsonAsync(Base + $"payments/{Uri.EscapeDataString(paymentId)}/refund",
            new { amount = Paise(amount), receipt = refundRef, notes = new Dictionary<string, string> { ["note"] = note } }, Http.Json, ct);
        return Refund(await Http.ReadAsync(res, "Razorpay", ct));
    }

    public async Task<GatewayRefund> GetRefundAsync(GatewayCredentials c, string orderId, string paymentId, string refundId, CancellationToken ct) =>
        Refund(await Http.ReadAsync(await Client(c).GetAsync(Base + $"refunds/{Uri.EscapeDataString(refundId)}", ct), "Razorpay", ct));

    public async Task TestAsync(GatewayCredentials c, CancellationToken ct) =>
        await Http.ReadAsync(await Client(c).GetAsync(Base + "orders?count=1", ct), "Razorpay", ct);
}

/// <summary>
/// Cashfree Payment Gateway API (x-api-version 2025-01-01; sandbox or production base URL by test mode). Orders are keyed by
/// our order_id; the payment status is fetched from the server (the checkout has no client signature); webhooks are signed
/// with base64 HMAC-SHA256 of timestamp + raw body using the client secret.
/// </summary>
public sealed class CashfreeGateway(IHttpClientFactory http) : IPaymentGateway
{
    public PaymentGateway Kind => PaymentGateway.Cashfree;
    public const string ApiVersion = "2025-01-01";

    private static string Base(GatewayCredentials c) => c.TestMode ? "https://sandbox.cashfree.com/pg/" : "https://api.cashfree.com/pg/";

    private HttpClient Client(GatewayCredentials c)
    {
        var client = http.CreateClient(c.UseSimulator ? "cashfree-sim" : "cashfree");
        client.DefaultRequestHeaders.Add("x-client-id", c.KeyId);
        client.DefaultRequestHeaders.Add("x-client-secret", c.Secret);
        client.DefaultRequestHeaders.Add("x-api-version", ApiVersion);
        return client;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Http.Json) };
        req.Headers.Add("x-idempotency-key", Guid.NewGuid().ToString());
        return await client.SendAsync(req, ct);
    }

    public async Task<GatewayOrder> CreateOrderAsync(GatewayCredentials c, CreateGatewayOrder o, CancellationToken ct)
    {
        var meta = new Dictionary<string, string>();
        if (o.ReturnUrl is not null) meta["return_url"] = o.ReturnUrl;
        if (o.NotifyUrl is not null) meta["notify_url"] = o.NotifyUrl;
        var body = new Dictionary<string, object?>
        {
            ["order_id"] = o.MerchantRef, ["order_amount"] = Math.Round(o.Amount, 2), ["order_currency"] = o.Currency,
            ["customer_details"] = new Dictionary<string, string?> { ["customer_id"] = o.CustomerId, ["customer_name"] = o.CustomerName, ["customer_email"] = o.CustomerEmail, ["customer_phone"] = o.CustomerPhone },
            ["order_meta"] = meta, ["order_note"] = o.Description.Length > 200 ? o.Description[..200] : o.Description, ["order_tags"] = o.Notes
        };
        var node = await Http.ReadAsync(await PostAsync(Client(c), Base(c) + "orders", body, ct), "Cashfree", ct);
        return new GatewayOrder(Http.Str(node["order_id"]) ?? o.MerchantRef, Http.Str(node["payment_session_id"]) ?? throw new GatewayException("Cashfree returned no payment session."));
    }

    public async Task<GatewayPaymentStatus> GetPaymentAsync(GatewayCredentials c, string orderId, string? paymentId, CancellationToken ct)
    {
        var node = await Http.ReadAsync(await Client(c).GetAsync(Base(c) + $"orders/{Uri.EscapeDataString(orderId)}/payments", ct), "Cashfree", ct);
        var items = (node as JsonArray)?.Where(x => x is not null).Select(x => x!).ToList() ?? [];
        var ok = items.FirstOrDefault(x => Http.Str(x["payment_status"]) == "SUCCESS");
        if (ok is not null) return new GatewayPaymentStatus(GatewayPaymentState.Captured, Http.Str(ok["cf_payment_id"]), Http.Num(ok["payment_amount"]), null);
        if (items.Count == 0 || items.Any(x => Http.Str(x["payment_status"]) is "PENDING" or "NOT_ATTEMPTED"))
            return new GatewayPaymentStatus(GatewayPaymentState.Pending, items.Select(x => Http.Str(x["cf_payment_id"])).FirstOrDefault(), null, "Not paid yet.");
        var last = items.Last();
        return new GatewayPaymentStatus(GatewayPaymentState.Failed, Http.Str(last["cf_payment_id"]), Http.Num(last["payment_amount"]), Http.Str(last["payment_message"]) ?? "Payment failed.");
    }

    public bool VerifyCheckoutSignature(GatewayCredentials c, string orderId, string paymentId, string signature) => false;

    public WebhookEvent ParseWebhook(GatewayCredentials c, string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        var ts = Http.Header(headers, "x-webhook-timestamp");
        var valid = !string.IsNullOrEmpty(ts) && GatewaySignatures.Same(GatewaySignatures.CashfreeWebhook(ts, rawBody, c.Secret), Http.Header(headers, "x-webhook-signature"));
        if (valid && long.TryParse(ts, out var ms) && DateTimeOffset.FromUnixTimeMilliseconds(ms) < DateTimeOffset.UtcNow.AddDays(-3)) valid = false;   // stale replay
        JsonNode? root = null;
        try { root = JsonNode.Parse(rawBody); } catch (JsonException) { }
        var type = Http.Str(root?["type"]) ?? "unknown";
        var data = root?["data"];
        var payment = data?["payment"];
        var refund = data?["refund"];
        var status = Http.Str(payment?["payment_status"]) ?? Http.Str(refund?["refund_status"]) ?? "";
        var eventId = $"{type}:{Http.Str(payment?["cf_payment_id"]) ?? Http.Str(refund?["refund_id"]) ?? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody)))[..16]}:{status}";
        if (!valid || root is null) return new WebhookEvent(valid && root is not null, eventId, type, WebhookKind.Other, null, null, null, null, null);
        var orderId = Http.Str(data?["order"]?["order_id"]) ?? Http.Str(refund?["order_id"]);
        return type switch
        {
            "PAYMENT_SUCCESS_WEBHOOK" when status == "SUCCESS" => new WebhookEvent(true, eventId, type, WebhookKind.PaymentCaptured, orderId, Http.Str(payment?["cf_payment_id"]), Http.Num(payment?["payment_amount"]), null, null),
            "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK" => new WebhookEvent(true, eventId, type, WebhookKind.PaymentFailed, orderId, Http.Str(payment?["cf_payment_id"]),
                Http.Num(payment?["payment_amount"]), null, Http.Str(payment?["payment_message"]) ?? "Payment not completed."),
            "REFUND_STATUS_WEBHOOK" => new WebhookEvent(true, eventId, type, status == "SUCCESS" ? WebhookKind.RefundProcessed : status is "CANCELLED" or "FAILED" ? WebhookKind.RefundFailed : WebhookKind.Other,
                orderId, Http.Str(refund?["cf_payment_id"]), Http.Num(refund?["refund_amount"]), Http.Str(refund?["refund_id"]), Http.Str(refund?["status_description"])),
            _ => new WebhookEvent(true, eventId, type, WebhookKind.Other, orderId, null, null, null, null)
        };
    }

    private static GatewayRefund Refund(JsonNode r) => new(Http.Str(r["refund_id"]) ?? "", Http.Str(r["refund_status"]) switch
    {
        "SUCCESS" => GatewayRefundState.Processed, "CANCELLED" or "FAILED" => GatewayRefundState.Failed, _ => GatewayRefundState.Pending
    }, Http.Num(r["refund_amount"]) ?? 0, Http.Str(r["status_description"]));

    public async Task<GatewayRefund> RefundAsync(GatewayCredentials c, string orderId, string paymentId, decimal amount, string refundRef, string note, CancellationToken ct) =>
        Refund(await Http.ReadAsync(await PostAsync(Client(c), Base(c) + $"orders/{Uri.EscapeDataString(orderId)}/refunds",
            new { refund_amount = Math.Round(amount, 2), refund_id = refundRef, refund_note = note }, ct), "Cashfree", ct));

    public async Task<GatewayRefund> GetRefundAsync(GatewayCredentials c, string orderId, string paymentId, string refundId, CancellationToken ct) =>
        Refund(await Http.ReadAsync(await Client(c).GetAsync(Base(c) + $"orders/{Uri.EscapeDataString(orderId)}/refunds/{Uri.EscapeDataString(refundId)}", ct), "Cashfree", ct));

    public async Task TestAsync(GatewayCredentials c, CancellationToken ct)
    {
        // An order that can't exist: 404 means the keys were accepted; 401/403 means they weren't.
        var res = await Client(c).GetAsync(Base(c) + $"orders/keycheck_{Guid.NewGuid():N}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound || res.IsSuccessStatusCode) return;
        await Http.ReadAsync(res, "Cashfree", ct);
    }
}
