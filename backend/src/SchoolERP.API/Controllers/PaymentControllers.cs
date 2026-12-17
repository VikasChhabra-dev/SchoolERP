using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

/// <summary>Online fee payments: parent checkout, office views, gateway settings and reconciliation.</summary>
[ApiController]
[Route("api/v1/payments")]
[Authorize(Policies.SchoolMember)]
public class PaymentsController(OnlinePaymentService payments, GatewayConfigService gateways, ReconciliationService recon) : ControllerBase
{
    // ----- parents -----

    [HttpGet("options")]
    public Task<PayOptions> Options([FromQuery] Guid studentId, CancellationToken ct) => payments.OptionsAsync(studentId, ct);

    [HttpPost("orders"), HasPermission(P.FeesPayOnline)]
    public Task<CheckoutStart> Order(CreateOrderRequest req, CancellationToken ct) => payments.CreateOrderAsync(req, ct);

    [HttpPost("verify")]
    public Task<TransactionResult> Verify(VerifyRequest req, CancellationToken ct) => payments.VerifyAsync(req, ct);

    /// <summary>Where a payment stands (asks the gateway if it's still open).</summary>
    [HttpPost("transactions/{id:guid}/check")]
    public Task<TransactionResult> Check(Guid id, CancellationToken ct) => payments.CheckStatusAsync(id, ct);

    [HttpGet("my")]
    public Task<IReadOnlyList<MyTransaction>> Mine([FromQuery] Guid studentId, CancellationToken ct) => payments.MineAsync(studentId, ct);

    // ----- office -----

    [HttpGet("transactions")]
    public Task<PagedResult<TransactionListItem>> Transactions([FromQuery] TransactionQuery q, CancellationToken ct) => payments.TransactionsAsync(q, ct);

    [HttpPost("transactions/{id:guid}/review")]
    public Task<TransactionListItem> Review(Guid id, ReviewRequest req, CancellationToken ct) => payments.ReviewAsync(id, req, ct);

    [HttpGet("summary")]
    public Task<OnlineSummary> Summary(CancellationToken ct) => payments.SummaryAsync(ct);

    // ----- gateway settings (payments.gateway.manage) -----

    [HttpGet("gateways"), HasPermission(P.GatewayManage)]
    public Task<IReadOnlyList<GatewayConfigView>> Gateways(CancellationToken ct) => gateways.ListAsync(ct);

    [HttpPut("gateways/{gateway}"), HasPermission(P.GatewayManage)]
    public Task<IReadOnlyList<GatewayConfigView>> SaveGateway(PaymentGateway gateway, SaveGatewayConfigRequest req, CancellationToken ct) => gateways.SaveAsync(gateway, req, ct);

    [HttpPost("gateways/{gateway}/test"), HasPermission(P.GatewayManage)]
    public Task<IReadOnlyList<GatewayConfigView>> TestGateway(PaymentGateway gateway, CancellationToken ct) => gateways.TestAsync(gateway, ct);

    // ----- reconciliation (finance.reports) -----

    [HttpPost("reconciliation/import"), HasPermission(P.FinanceReports), RequestSizeLimit(10_000_000)]
    public async Task<ReconImportResult> Import([FromForm] PaymentGateway gateway, [FromForm] bool amountsInPaise, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await recon.ImportAsync(gateway, file.FileName, s, amountsInPaise, ct);
    }

    [HttpGet("reconciliation"), HasPermission(P.FinanceReports)]
    public Task<PagedResult<ReconRow>> Recon([FromQuery] ReconciliationStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        recon.ListAsync(status, page, pageSize, ct);

    [HttpGet("reconciliation/summary"), HasPermission(P.FinanceReports)]
    public Task<ReconSummary> ReconSummary(CancellationToken ct) => recon.SummaryAsync(ct);

    [HttpPost("reconciliation/{id:guid}/resolve"), HasPermission(P.FinanceReports)]
    public Task<ReconRow> Resolve(Guid id, Application.Fees.ReasonRequest req, CancellationToken ct) => recon.ResolveAsync(id, req.Reason, ct);
}

/// <summary>Runs work inside a school's context for requests that carry no login (webhooks, the hosted checkout page).</summary>
public sealed class SchoolContextRunner(IServiceScopeFactory scopes)
{
    public async Task<T> RunAsync<T>(Guid schoolId, Guid? actingUser, Func<IServiceProvider, Task<T>> work)
    {
        using var scope = scopes.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>();
        ctx.RunAsSystem(schoolId);
        if (actingUser is not null) ctx.ActAs(actingUser);
        return await work(scope.ServiceProvider);
    }

    public async Task<T> SystemAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        return await work(scope.ServiceProvider);
    }
}

/// <summary>Gateway webhooks. No login: authenticity comes from the signature, checked with the school's webhook secret.</summary>
[ApiController]
[Route("api/v1/payments/webhooks")]
[AllowAnonymous]
public class PaymentWebhooksController(SchoolContextRunner runner, ILogger<PaymentWebhooksController> log) : ControllerBase
{
    [HttpPost("{gateway}/{schoolCode}")]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> Receive(string gateway, string schoolCode, CancellationToken ct)
    {
        if (!Enum.TryParse<PaymentGateway>(gateway, true, out var g) || !GatewayConfigService.Supported.Contains(g)) return NotFound();
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        var school = await runner.SystemAsync(sp => sp.GetRequiredService<AppDbContext>().Schools.Where(s => s.Code == schoolCode).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct));
        if (school is null) return NotFound();
        try
        {
            var ok = await runner.RunAsync(school.Value, null, sp => sp.GetRequiredService<OnlinePaymentService>().HandleWebhookAsync(g, body, headers, ct));
            return ok ? Ok(new { received = true }) : Unauthorized();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Let the gateway retry later; the event wasn't marked processed.
            log.LogError(e, "Webhook {Gateway} for {School} failed", g, schoolCode);
            return StatusCode(500);
        }
    }
}

/// <summary>
/// Hosted checkout opened from the parent app (or any browser) with a one-time link. It loads the gateway's own checkout
/// (Razorpay checkout.js or Cashfree's JS SDK) for the order the server created; the result is verified on the server.
/// </summary>
[ApiController]
[Route("pay")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class HostedCheckoutController(SchoolContextRunner runner, ISecretHasher hasher, IConfiguration config, IServiceProvider root) : ControllerBase
{
    private async Task<(Guid School, Guid Txn)?> ResolveAsync(string token, CancellationToken ct) =>
        await runner.SystemAsync(sp => OnlinePaymentService.ResolveTokenAsync(sp.GetRequiredService<AppDbContext>(), hasher, token, ct));

    private bool AllowedReturn(string? r)
    {
        if (string.IsNullOrWhiteSpace(r) || r.Length > 300) return false;
        var prefixes = config.GetSection("Payments:AppReturnPrefixes").Get<string[]>() ?? ["schoolerp://", "exp://", "exps://"];
        return prefixes.Any(p => r.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet("{token}")]
    public async Task<IActionResult> Page(string token, [FromQuery] string? r, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return Html(Shell("Link not valid", "<p>This payment link isn't valid. Start the payment again from the app.</p>", null, null), 404);
        var h = await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<OnlinePaymentService>().HostedAsync(found.Value.Txn, ct));
        var back = AllowedReturn(r) ? r : null;
        if (h.Status == PaymentStatus.Success) return Html(Result(h.TransactionId, true, $"₹{h.Amount:#,##0.##} paid. Receipt {h.ReceiptNumber}.", back));
        if (h.Expired) return Html(Shell("Link expired", "<p>This payment link has expired. Start the payment again from the app.</p>", back is null ? null : $"{back}?txn={h.TransactionId}&status=expired", null));
        return Html(Checkout(h, token, back));
    }

    [HttpGet("{token}/status")]
    public async Task<IActionResult> Status(string token, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        return Ok(await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<OnlinePaymentService>().ResultAsync(found.Value.Txn, ct)));
    }

    [HttpPost("{token}/verify")]
    public async Task<IActionResult> Verify(string token, VerifyRequest req, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        if (req.TransactionId != Guid.Empty && req.TransactionId != found.Value.Txn) return BadRequest(new { title = "This link belongs to a different payment." });
        try
        {
            return Ok(await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<OnlinePaymentService>().VerifyHostedAsync(found.Value.Txn, req with { TransactionId = found.Value.Txn }, ct)));
        }
        catch (BusinessRuleException e) { return UnprocessableEntity(new { title = e.Message }); }
    }

    /// <summary>Cashfree sends the customer back here after checkout; the server checks the order with Cashfree.</summary>
    [HttpGet("return/{txnId:guid}")]
    public async Task<IActionResult> Return(Guid txnId, [FromQuery] string? r, CancellationToken ct)
    {
        var school = await runner.SystemAsync(sp => sp.GetRequiredService<AppDbContext>().PaymentTransactions.IgnoreQueryFilters().Where(t => t.Id == txnId).Select(t => (Guid?)t.SchoolId).FirstOrDefaultAsync(ct));
        if (school is null) return NotFound();
        var res = await runner.RunAsync(school.Value, null, sp => sp.GetRequiredService<OnlinePaymentService>().CheckForJobAsync(txnId, ct));
        var back = AllowedReturn(r) ? r : null;
        return Html(res.Status == PaymentStatus.Success ? Result(txnId, true, $"₹{res.Amount:#,##0.##} paid. Receipt {res.ReceiptNumber}.", back)
            : res.Status == PaymentStatus.Failed ? Result(txnId, false, res.Message ?? "The payment didn't go through.", back)
            : Result(txnId, false, "We're waiting for the bank to confirm. You'll get a notice as soon as it does; please don't pay again.", back, pending: true));
    }

    /// <summary>DEVELOPMENT ONLY: completes the order in the gateway simulator, then delivers the signed webhook like the gateway would.</summary>
    [HttpPost("{token}/simulate")]
    public async Task<IActionResult> Simulate(string token, [FromQuery] bool success, CancellationToken ct)
    {
        var sim = root.GetService<IGatewaySimulator>();
        if (sim is null) return NotFound();
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        var (school, txnId) = found.Value;
        var info = await runner.RunAsync(school, null, async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var t = await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == txnId, ct);
            var cfgs = sp.GetRequiredService<GatewayConfigService>();
            var creds = cfgs.Credentials((await cfgs.ForAsync(t.Gateway, ct))!);
            if (!creds.UseSimulator) throw new BusinessRuleException("This payment uses real gateway keys.");
            var (paymentId, signature) = sim.Complete(t.Gateway, creds, t.GatewayOrderId, success);
            var hook = sim.Webhook(t.Gateway, creds, t.GatewayOrderId, paymentId, success);
            return (t.Gateway, t.GatewayOrderId, paymentId, signature, hook);
        });
        var code = await runner.SystemAsync(sp => sp.GetRequiredService<AppDbContext>().Schools.Where(s => s.Id == school).Select(s => s.Code).FirstAsync(ct));
        _ = Task.Run(async () =>
        {
            await Task.Delay(400);
            try { await runner.RunAsync(school, null, sp => sp.GetRequiredService<OnlinePaymentService>().HandleWebhookAsync(info.Gateway, info.hook.Body, info.hook.Headers, CancellationToken.None)); }
            catch { /* the verify call or the status job records it anyway */ }
        }, CancellationToken.None);
        _ = code;
        return Ok(new { paymentId = info.paymentId, orderId = info.GatewayOrderId, signature = info.signature });
    }

    // ---------------- HTML ----------------

    private ContentResult Html(string html, int status = 200) => CheckoutPages.Html(Response, html, status);
    private string Shell(string title, string body, string? backUrl, string? script) => CheckoutPages.Shell(Response, title, body, backUrl, script);
    private string Result(Guid txnId, bool ok, string message, string? back, bool pending = false) => CheckoutPages.Result(Response, txnId, ok, message, back, pending);
    private string Checkout(HostedCheckout h, string token, string? back) => CheckoutPages.Checkout(Response, h, token, back, "/pay/", "School fee payment");
}

/// <summary>The hosted checkout HTML (school fees and admission application fees share it).</summary>
internal static class CheckoutPages
{

    internal static ContentResult Html(HttpResponse Response, string html, int status = 200)
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return new ContentResult { Content = html, ContentType = "text/html; charset=utf-8", StatusCode = status };
    }

    internal static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    internal static string J(object? o) => JsonSerializer.Serialize(o).Replace("<", "\\u003c");

    internal static string Shell(HttpResponse Response, string title, string body, string? backUrl, string? script, string? nonce = null)
    {
        nonce ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self' 'nonce-{nonce}' https://checkout.razorpay.com https://sdk.cashfree.com; " +
            "frame-src https://api.razorpay.com https://checkout.razorpay.com https://*.cashfree.com; connect-src 'self' https://*.razorpay.com https://*.cashfree.com; " +
            "img-src 'self' data: https:; style-src 'self' 'unsafe-inline'; form-action 'self' https://*.razorpay.com https://*.cashfree.com; frame-ancestors 'none'; base-uri 'none'";
        return $$"""
<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{{E(title)}}</title>
<style>body{font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif;background:#f8fafc;color:#0f172a;margin:0;display:flex;min-height:100vh;align-items:center;justify-content:center}
.card{background:#fff;border:1px solid #e2e8f0;border-radius:16px;padding:28px;max-width:420px;width:calc(100% - 32px);box-shadow:0 10px 30px rgba(15,23,42,.06)}
h1{font-size:20px;margin:0 0 6px}.muted{color:#64748b;font-size:14px}.amt{font-size:34px;font-weight:700;margin:18px 0 4px}
button,.btn{display:block;width:100%;box-sizing:border-box;text-align:center;padding:13px;border-radius:10px;border:0;background:#2563eb;color:#fff;font-size:16px;font-weight:600;margin-top:12px;cursor:pointer;text-decoration:none}
button.secondary,.btn.secondary{background:#fff;color:#0f172a;border:1px solid #cbd5e1}.tag{display:inline-block;background:#fef3c7;color:#92400e;border-radius:999px;padding:2px 10px;font-size:12px;font-weight:600}
.ok{color:#047857}.bad{color:#b91c1c}.row{display:flex;justify-content:space-between;font-size:14px;padding:6px 0;border-bottom:1px solid #f1f5f9}#msg{margin-top:12px;font-size:14px}</style></head>
<body><main class="card">{{body}}{{(backUrl is null ? "" : $"<a class=\"btn secondary\" href=\"{E(backUrl)}\">Back to the app</a>")}}</main>{{(script is null ? "" : $"<script nonce=\"{nonce}\">{script}</script>")}}</body></html>
""";
    }

    internal static string Result(HttpResponse Response, Guid txnId, bool ok, string message, string? back, bool pending = false)
    {
        var url = back is null ? null : $"{back}{(back.Contains('?') ? "&" : "?")}txn={txnId}&status={(ok ? "success" : pending ? "pending" : "failed")}";
        var body = $"<h1 class=\"{(ok ? "ok" : pending ? "" : "bad")}\">{(ok ? "Payment successful" : pending ? "Payment being confirmed" : "Payment not completed")}</h1><p class=\"muted\">{E(message)}</p>";
        var status = ok ? "success" : pending ? "pending" : "failed";
        // After a Cashfree redirect the app's return address comes from the checkout page (same tab, sessionStorage).
        var script = url is not null ? $"setTimeout(function(){{location.href={J(url)}}},2500);"
            : $"try{{var b=sessionStorage.getItem('erp_back');if(b){{sessionStorage.removeItem('erp_back');setTimeout(function(){{location.href=b+(b.indexOf('?')>=0?'&':'?')+'txn={txnId}&status={status}';}},2500);}}}}catch(e){{}}";
        return Shell(Response, ok ? "Payment successful" : "Payment", body, url, script);
    }

    internal static string Checkout(HttpResponse Response, HostedCheckout h, string token, string? back, string basePath, string heading)
    {
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var backJs = back is null ? "null" : J(back);
        var test = h.TestMode ? "<p><span class=\"tag\">Test mode · no real money</span></p>" : "";
        var body = $"""
<p class="muted">{E(h.SchoolName)}</p><h1>{E(heading)}</h1>{test}
<div class="amt">₹{h.Amount:#,##0.##}</div><p class="muted">{E(h.StudentName)} · {E(h.Description)}</p>
<div class="row"><span>Pay with</span><span>{(h.Simulator ? "Gateway simulator (development)" : h.Gateway.ToString())}</span></div>
<button id="pay">Pay ₹{h.Amount:#,##0.##}</button>{(h.Simulator ? "<button id=\"fail\" class=\"secondary\">Simulate a failed payment</button>" : "")}<div id="msg" class="muted"></div>
""";
        var common = $$"""
var token={{J(token)}}, back={{backJs}}, txn={{J(h.TransactionId)}}, base={{J(basePath)}};
function msg(t,c){var m=document.getElementById('msg');m.textContent=t;m.className=c||'muted';}
function done(status){ if(back){location.href=back+(back.indexOf('?')>=0?'&':'?')+'txn='+txn+'&status='+status;} else {location.reload();} }
function verify(body){ msg('Confirming with the bank…'); fetch(base+token+'/verify',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)})
  .then(function(r){return r.json().then(function(j){return {ok:r.ok,j:j};});}).then(function(x){
    if(!x.ok){msg(x.j.title||'The payment could not be verified.','bad');return;}
    if(x.j.status==='Success'){msg('Paid. Receipt '+x.j.receiptNumber+'.','ok');setTimeout(function(){done('success');},1200);}
    else if(x.j.status==='Failed'){msg(x.j.message||'The payment did not go through.','bad');}
    else {msg('Waiting for the bank to confirm. Please don\'t pay again.');setTimeout(function(){done('pending');},2500);} })
  .catch(function(){msg('No connection. If money was taken it will be confirmed automatically.','bad');}); }
""";
        string script;
        if (h.Simulator)
            script = common + $$"""
function sim(ok){ msg('Processing…'); fetch(base+token+'/simulate?success='+ok,{method:'POST'}).then(function(r){return r.json();}).then(function(j){
  verify({transactionId:txn,paymentId:j.paymentId,orderId:j.orderId,signature:j.signature}); }); }
document.getElementById('pay').onclick=function(){sim(true);}; var f=document.getElementById('fail'); if(f) f.onclick=function(){sim(false);};
""";
        else if (h.Gateway == PaymentGateway.Razorpay)
            script = common + "var opts=" + J(new
            {
                key = h.PublicKey, amount = (long)Math.Round(h.Amount * 100), currency = "INR", name = h.SchoolName, description = h.Description, order_id = h.GatewayOrderId,
                prefill = new { name = h.PayerName, email = h.PayerEmail ?? "", contact = h.PayerPhone ?? "" }, theme = new { color = "#2563eb" }
            }) + """
;
var s=document.createElement('script');s.src='https://checkout.razorpay.com/v1/checkout.js';document.head.appendChild(s);
document.getElementById('pay').onclick=function(){ if(!window.Razorpay){msg('Loading the payment window…');return;}
  opts.handler=function(r){verify({transactionId:txn,paymentId:r.razorpay_payment_id,orderId:r.razorpay_order_id,signature:r.razorpay_signature});};
  opts.modal={ondismiss:function(){msg('Payment window closed. You can try again.');}};
  var rzp=new Razorpay(opts); rzp.on('payment.failed',function(r){msg((r.error&&r.error.description)||'The payment failed.','bad');}); rzp.open(); };
""";

        else
            script = common + $$"""
var s=document.createElement('script');s.src='https://sdk.cashfree.com/js/v3/cashfree.js';document.head.appendChild(s);
document.getElementById('pay').onclick=function(){ if(!window.Cashfree){msg('Loading the payment window…');return;}
  try{ if(back) sessionStorage.setItem('erp_back', back); }catch(e){}
  var cf=Cashfree({mode:{{J(h.TestMode ? "sandbox" : "production")}}}); cf.checkout({paymentSessionId:{{J(h.SessionId)}},redirectTarget:'_self'}); };
""";
        return Shell(Response, heading, body, null, script, nonce);
    }
}
