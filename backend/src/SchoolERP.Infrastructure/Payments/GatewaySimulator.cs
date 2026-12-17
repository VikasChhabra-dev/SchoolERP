using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Payments;

/// <summary>
/// DEVELOPMENT ONLY (registered when Payments:Simulator:Enabled is true, which only appsettings.Development.json sets).
/// Answers the Razorpay and Cashfree HTTP endpoints the adapters call, in memory, so the real adapter code, signature checks,
/// webhooks and settlement run end to end without network access or real keys. Keys must start with "sim_". Never a
/// substitute for testing with the gateways' own sandbox before going live.
/// </summary>
public sealed class GatewaySimulatorStore : IGatewaySimulator
{
    private sealed class Order { public string Id = ""; public PaymentGateway Gateway; public decimal Amount; public string Reference = ""; public List<string> Payments = []; }
    private sealed class Payment { public string Id = ""; public string OrderId = ""; public decimal Amount; public string Status = "created"; public string? Error; public DateTime At; }
    private sealed class Refund { public string Id = ""; public string PaymentId = ""; public string OrderId = ""; public decimal Amount; public string Status = "processed"; }

    private readonly ConcurrentDictionary<string, Order> _orders = new();
    private readonly ConcurrentDictionary<string, Payment> _payments = new();
    private readonly ConcurrentDictionary<string, Refund> _refunds = new();
    private static string NewId(string prefix) => prefix + Convert.ToHexStringLower(Guid.NewGuid().ToByteArray())[..14];

    /// <summary>When set, the next refund is reported as pending (tests use this to exercise Processing → Completed/Failed).</summary>
    public string? NextRefundStatus { get; set; }

    public (string PaymentId, string? Signature) Complete(PaymentGateway gateway, GatewayCredentials c, string orderId, bool success)
    {
        if (!_orders.TryGetValue(orderId, out var o)) throw new GatewayException("Unknown order.");
        var p = new Payment
        {
            Id = gateway == PaymentGateway.Razorpay ? NewId("pay_sim") : (DateTime.UtcNow.Ticks % 9_000_000_000 + 1_000_000_000).ToString(), OrderId = orderId, Amount = o.Amount,
            Status = success ? (gateway == PaymentGateway.Razorpay ? "captured" : "SUCCESS") : (gateway == PaymentGateway.Razorpay ? "failed" : "FAILED"),
            Error = success ? null : "Payment declined by the bank (simulated).", At = DateTime.UtcNow
        };
        _payments[p.Id] = p;
        lock (o.Payments) o.Payments.Add(p.Id);
        return (p.Id, gateway == PaymentGateway.Razorpay ? GatewaySignatures.RazorpayPayment(orderId, p.Id, c.Secret) : null);
    }

    public (string Body, Dictionary<string, string> Headers) Webhook(PaymentGateway gateway, GatewayCredentials c, string orderId, string paymentId, bool success)
    {
        var p = _payments[paymentId];
        if (gateway == PaymentGateway.Razorpay)
        {
            var body = JsonSerializer.Serialize(new
            {
                entity = "event", account_id = "acc_sim", @event = success ? "payment.captured" : "payment.failed", contains = new[] { "payment" },
                payload = new { payment = new { entity = new { id = p.Id, entity = "payment", amount = (long)(p.Amount * 100), currency = "INR", status = p.Status, order_id = orderId, error_description = p.Error } } },
                created_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            return (body, new Dictionary<string, string> { ["X-Razorpay-Signature"] = GatewaySignatures.RazorpayWebhook(body, c.WebhookSecret), ["x-razorpay-event-id"] = NewId("evt_sim") });
        }
        var cf = JsonSerializer.Serialize(new
        {
            data = new
            {
                order = new { order_id = orderId, order_amount = p.Amount, order_currency = "INR" },
                payment = new { cf_payment_id = p.Id, payment_status = p.Status, payment_amount = p.Amount, payment_currency = "INR", payment_message = p.Error ?? "Simulated payment", payment_time = DateTime.UtcNow.ToString("O") }
            },
            event_time = DateTime.UtcNow.ToString("O"), type = success ? "PAYMENT_SUCCESS_WEBHOOK" : "PAYMENT_FAILED_WEBHOOK"
        });
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        return (cf, new Dictionary<string, string> { ["x-webhook-timestamp"] = ts, ["x-webhook-signature"] = GatewaySignatures.CashfreeWebhook(ts, cf, c.Secret) });
    }

    /// <summary>Settles a pending refund in the simulator and returns the gateway webhook for it.</summary>
    public (string Body, Dictionary<string, string> Headers) RefundWebhook(PaymentGateway gateway, GatewayCredentials c, string refundId, bool success)
    {
        var r = _refunds[refundId];
        r.Status = gateway == PaymentGateway.Razorpay ? (success ? "processed" : "failed") : (success ? "SUCCESS" : "CANCELLED");
        if (gateway == PaymentGateway.Razorpay)
        {
            var body = JsonSerializer.Serialize(new { entity = "event", @event = success ? "refund.processed" : "refund.failed",
                payload = new { refund = new { entity = new { id = r.Id, payment_id = r.PaymentId, amount = (long)(r.Amount * 100), status = r.Status } } } });
            return (body, new Dictionary<string, string> { ["X-Razorpay-Signature"] = GatewaySignatures.RazorpayWebhook(body, c.WebhookSecret), ["x-razorpay-event-id"] = NewId("evt_sim") });
        }
        var cf = JsonSerializer.Serialize(new { data = new { refund = new { refund_id = r.Id, order_id = r.OrderId, cf_payment_id = r.PaymentId, refund_amount = r.Amount, refund_status = r.Status } }, type = "REFUND_STATUS_WEBHOOK" });
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        return (cf, new Dictionary<string, string> { ["x-webhook-timestamp"] = ts, ["x-webhook-signature"] = GatewaySignatures.CashfreeWebhook(ts, cf, c.Secret) });
    }

    // ---------------- HTTP ----------------

    internal async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        var body = req.Content is null ? null : JsonNode.Parse(await req.Content.ReadAsStringAsync(ct) is { Length: > 0 } s ? s : "{}");
        return req.RequestUri.Host.Contains("razorpay") ? Razorpay(req, path, body) : Cashfree(req, path, body);
    }

    private static HttpResponseMessage Json(object o, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(o is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(o), Encoding.UTF8, "application/json") };

    private HttpResponseMessage Razorpay(HttpRequestMessage req, string path, JsonNode? body)
    {
        var auth = req.Headers.Authorization?.Parameter;
        var key = auth is null ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(auth)).Split(':')[0];
        if (!key.StartsWith("sim_")) return Json(new { error = new { code = "BAD_REQUEST_ERROR", description = "Authentication failed" } }, HttpStatusCode.Unauthorized);
        var seg = path.Trim('/').Split('/');   // v1/...
        object PaymentJson(Payment p) => new { id = p.Id, entity = "payment", amount = (long)(p.Amount * 100), currency = "INR", status = p.Status, order_id = p.OrderId, error_description = p.Error };
        object RefundJson(Refund r) => new { id = r.Id, entity = "refund", amount = (long)(r.Amount * 100), payment_id = r.PaymentId, status = r.Status };
        switch (req.Method.Method, seg.Length > 1 ? seg[1] : "", seg.Length)
        {
            case ("POST", "orders", 2):
                var o = new Order { Id = NewId("order_sim"), Gateway = PaymentGateway.Razorpay, Amount = body!["amount"]!.GetValue<long>() / 100m, Reference = body["receipt"]?.GetValue<string>() ?? "" };
                _orders[o.Id] = o;
                return Json(new { id = o.Id, entity = "order", amount = (long)(o.Amount * 100), currency = "INR", receipt = o.Reference, status = "created" });
            case ("GET", "orders", 2): return Json(new { entity = "collection", count = 0, items = Array.Empty<object>() });
            case ("GET", "orders", 4) when seg[3] == "payments":
                if (!_orders.TryGetValue(seg[2], out var ord)) return Json(new { error = new { description = "The id provided does not exist" } }, HttpStatusCode.BadRequest);
                return Json(new { entity = "collection", count = ord.Payments.Count, items = ord.Payments.Select(id => PaymentJson(_payments[id])).ToArray() });
            case ("GET", "payments", 3):
                return _payments.TryGetValue(seg[2], out var p) ? Json(PaymentJson(p)) : Json(new { error = new { description = "The id provided does not exist" } }, HttpStatusCode.BadRequest);
            case ("POST", "payments", 4) when seg[3] == "capture":
                var cp = _payments[seg[2]]; cp.Status = "captured"; return Json(PaymentJson(cp));
            case ("POST", "payments", 4) when seg[3] == "refund":
                var pay = _payments[seg[2]];
                var r = new Refund { Id = NewId("rfnd_sim"), PaymentId = pay.Id, OrderId = pay.OrderId, Amount = body!["amount"]!.GetValue<long>() / 100m, Status = NextRefundStatus ?? "processed" };
                NextRefundStatus = null;
                _refunds[r.Id] = r;
                return Json(RefundJson(r));
            case ("GET", "refunds", 3):
                return _refunds.TryGetValue(seg[2], out var rf) ? Json(RefundJson(rf)) : Json(new { error = new { description = "The id provided does not exist" } }, HttpStatusCode.BadRequest);
        }
        return Json(new { error = new { description = $"Simulator: {req.Method} {path} not supported" } }, HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Cashfree(HttpRequestMessage req, string path, JsonNode? body)
    {
        var id = req.Headers.TryGetValues("x-client-id", out var v) ? v.First() : "";
        if (!id.StartsWith("sim_")) return Json(new { message = "authentication Failed", code = "request_failed", type = "authentication_error" }, HttpStatusCode.Unauthorized);
        var seg = path.Trim('/').Split('/');   // pg/orders/...
        object RefundJson(Refund r) => new { refund_id = r.Id, order_id = r.OrderId, cf_payment_id = r.PaymentId, refund_amount = r.Amount, refund_status = r.Status, entity = "refund" };
        switch (req.Method.Method, seg.Length)
        {
            case ("POST", 2):
                var o = new Order { Id = body!["order_id"]!.GetValue<string>(), Gateway = PaymentGateway.Cashfree, Amount = body["order_amount"]!.GetValue<decimal>() };
                if (!_orders.TryAdd(o.Id, o)) return Json(new { message = "order_id already exists", code = "order_already_exists" }, HttpStatusCode.Conflict);
                return Json(new { cf_order_id = DateTime.UtcNow.Ticks.ToString(), order_id = o.Id, order_amount = o.Amount, order_currency = "INR", order_status = "ACTIVE",
                    payment_session_id = "session_sim_" + Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()) });
            case ("GET", 3):
                return _orders.TryGetValue(seg[2], out var ord) ? Json(new { order_id = ord.Id, order_amount = ord.Amount, order_status = "ACTIVE" })
                    : Json(new { message = "order not found", code = "order_not_found" }, HttpStatusCode.NotFound);
            case ("GET", 4) when seg[3] == "payments":
                if (!_orders.TryGetValue(seg[2], out var o2)) return Json(new { message = "order not found" }, HttpStatusCode.NotFound);
                return Json(o2.Payments.Select(pid => _payments[pid]).Select(p => new { cf_payment_id = p.Id, order_id = p.OrderId, payment_status = p.Status, payment_amount = p.Amount, payment_message = p.Error }).ToArray());
            case ("POST", 4) when seg[3] == "refunds":
                var paid = _orders[seg[2]].Payments.Select(pid => _payments[pid]).First(p => p.Status == "SUCCESS");
                var r = new Refund { Id = body!["refund_id"]!.GetValue<string>(), PaymentId = paid.Id, OrderId = seg[2], Amount = body["refund_amount"]!.GetValue<decimal>(), Status = NextRefundStatus is "pending" ? "PENDING" : "SUCCESS" };
                NextRefundStatus = null;
                _refunds[r.Id] = r;
                return Json(RefundJson(r));
            case ("GET", 5) when seg[3] == "refunds":
                return _refunds.TryGetValue(seg[4], out var rf) ? Json(RefundJson(rf)) : Json(new { message = "refund not found" }, HttpStatusCode.NotFound);
        }
        return Json(new { message = $"Simulator: {req.Method} {path} not supported" }, HttpStatusCode.NotFound);
    }
}

/// <summary>Primary HTTP handler for the "-sim" clients: routes requests to the in-memory simulator.</summary>
public sealed class GatewaySimulatorHandler(GatewaySimulatorStore store) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => store.HandleAsync(request, ct);
}
