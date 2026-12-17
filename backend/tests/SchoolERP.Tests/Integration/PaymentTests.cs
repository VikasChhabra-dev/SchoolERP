using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Payments;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 10. The Development seed configures Razorpay with simulator keys ("sim_…", test mode). The simulator answers the
/// real adapter's HTTP calls and signs checkout results and webhooks with the configured secrets, so these tests go through
/// the same code as a live gateway: order → checkout signature → verify / webhook → receipt → refund → reconciliation.
/// Each test admits its own Class 1 student linked to the demo parent.
/// </summary>
public class PaymentTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;
    private static readonly GatewayCredentials Rzp = new("sim_rzp_demo", "sim_rzp_secret_demo_key", "sim_rzp_webhook_secret", true, true);

    private GatewaySimulatorStore Sim => api.Services.GetRequiredService<GatewaySimulatorStore>();

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static async Task<HttpStatusCode> Status(Task<HttpResponseMessage> call) => (await call).StatusCode;

    private async Task<T> InSchoolAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var school = await db.Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        using var s2 = api.Services.CreateScope();
        s2.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem(school);
        return await work(s2.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static int _seq;

    /// <summary>A new Class 1 A student linked to the demo parent, with dues generated from the Class 1 structure.</summary>
    private async Task<Guid> NewChildAsync(bool canPay = true)
    {
        var id = await InSchoolAsync(async db =>
        {
            var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent);
            var section = await db.Sections.FirstAsync(s => s.Class.Name == "Class 1" && s.Name == "A" && s.AcademicSessionId == session.Id);
            var parentUser = await db.Users.IgnoreQueryFilters().Where(u => u.Email == "parent@demo-school.in").Select(u => u.Id).FirstAsync();
            var parent = await db.Parents.FirstAsync(p => p.UserId == parentUser);
            var n = Interlocked.Increment(ref _seq);
            var st = new Student { AdmissionNumber = $"P10/{Guid.NewGuid():N}"[..12], AdmissionDate = session.StartDate, FirstName = $"Pay{n}", LastName = "Test",
                DateOfBirth = new(2019, 6, 6), Gender = Gender.Male };
            db.Students.Add(st);
            db.StudentEnrollments.Add(new StudentEnrollment { StudentId = st.Id, AcademicSessionId = session.Id, SectionId = section.Id, RollNumber = 200 + n, EnrolledOn = session.StartDate });
            db.ParentStudentMappings.Add(new ParentStudentMapping { ParentId = parent.Id, StudentId = st.Id, Relationship = "Father", CanPayFees = canPay });
            await db.SaveChangesAsync();
            return st.Id;
        });
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var structure = (await acc.GetFromJsonAsync<List<StructureListItem>>("/api/v1/fees/structures", J))!.Single(s => s.ClassName == "Class 1");
        await Ok<GenerateResult>(acc.PostAsync($"/api/v1/fees/structures/{structure.Id}/generate", null));
        return id;
    }

    /// <summary>Ledger balance = open dues − money held as advance (online overpayments not yet applied or refunded).</summary>
    private Task AssertLedgerBalancedAsync(Guid studentId) => InSchoolAsync(async db =>
    {
        var ledger = await db.StudentFeeLedgers.Where(l => l.StudentId == studentId).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
        var open = await db.FeeDemands.Where(d => d.StudentId == studentId && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid))
            .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount)) ?? 0;
        var payments = await db.FeePayments.Where(p => p.StudentId == studentId).Select(p => p.Id).ToListAsync();
        var advance = (await OnlinePaymentService.UnallocatedAsync(db, payments, default)).Values.Sum();
        Assert.Equal(open - advance, ledger);
        return true;
    });

    private async Task<(HttpClient Parent, CheckoutStart Start, PaymentTransaction Txn)> OrderAsync(Guid student, IReadOnlyList<Guid>? demands = null)
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var start = await Ok<CheckoutStart>(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(student, demands), J));
        var txn = await InSchoolAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == start.TransactionId));
        return (parent, start, txn);
    }

    private async Task<HttpResponseMessage> PostWebhookAsync(string body, Dictionary<string, string> headers, string gateway = "razorpay", string school = Demo)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/webhooks/{gateway}/{school}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        return await api.CreateClient().SendAsync(req);
    }

    private Task<int> ReceiptsForAsync(Guid txnId) => InSchoolAsync(db => db.FeePayments.CountAsync(p => p.PaymentTransactionId == txnId && p.Amount > 0));

    // ---------------------------------------------------------------- signatures (pure)

    [Fact]
    public void Signatures_match_the_gateways_published_algorithms()
    {
        // HMAC-SHA256 reference vector (RFC 4231 style check against a known value computed independently).
        Assert.Equal("f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
            GatewaySignatures.HmacHex("key", "The quick brown fox jumps over the lazy dog"));
        Assert.Equal(GatewaySignatures.HmacHex("s3cret", "order_1|pay_1"), GatewaySignatures.RazorpayPayment("order_1", "pay_1", "s3cret"));
        Assert.Equal(GatewaySignatures.HmacHex("whsec", "{\"a\":1}"), GatewaySignatures.RazorpayWebhook("{\"a\":1}", "whsec"));
        Assert.Equal("97yD9DBThCSxMpjmqm+xQ+9NWaFJRhdZl0edvC0aPNg=", GatewaySignatures.CashfreeWebhook("The quick brown fox ", "jumps over the lazy dog", "key"));
        Assert.True(GatewaySignatures.Same("abc", " abc "));
        Assert.False(GatewaySignatures.Same("abc", "abd"));
        Assert.False(GatewaySignatures.Same(null, "abc"));
    }

    [Fact]
    public void Adapters_reject_tampered_signatures_and_webhooks()
    {
        var rzp = new RazorpayGateway(null!);
        var sig = GatewaySignatures.RazorpayPayment("order_9", "pay_9", Rzp.Secret);
        Assert.True(rzp.VerifyCheckoutSignature(Rzp, "order_9", "pay_9", sig));
        Assert.False(rzp.VerifyCheckoutSignature(Rzp, "order_8", "pay_9", sig));
        Assert.False(rzp.VerifyCheckoutSignature(Rzp, "order_9", "pay_9", sig.Replace(sig[0], sig[0] == 'a' ? 'b' : 'a')));

        var body = "{\"event\":\"payment.captured\",\"payload\":{\"payment\":{\"entity\":{\"id\":\"pay_9\",\"order_id\":\"order_9\",\"amount\":12345,\"status\":\"captured\"}}}}";
        var good = rzp.ParseWebhook(Rzp, body, new Dictionary<string, string> { ["X-Razorpay-Signature"] = GatewaySignatures.RazorpayWebhook(body, Rzp.WebhookSecret), ["x-razorpay-event-id"] = "evt_1" });
        Assert.True(good.SignatureValid);
        Assert.Equal(WebhookKind.PaymentCaptured, good.Kind);
        Assert.Equal(123.45m, good.Amount);
        Assert.Equal("order_9", good.OrderId);
        var bad = rzp.ParseWebhook(Rzp, body.Replace("12345", "99999"), new Dictionary<string, string> { ["X-Razorpay-Signature"] = GatewaySignatures.RazorpayWebhook(body, Rzp.WebhookSecret) });
        Assert.False(bad.SignatureValid);

        var cf = new CashfreeGateway(null!);
        var cfCreds = new GatewayCredentials("app", "cfsecret", "", true, true);
        var cfBody = "{\"data\":{\"order\":{\"order_id\":\"FEE1\",\"order_amount\":500},\"payment\":{\"cf_payment_id\":77,\"payment_status\":\"SUCCESS\",\"payment_amount\":500}},\"type\":\"PAYMENT_SUCCESS_WEBHOOK\"}";
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var ok = cf.ParseWebhook(cfCreds, cfBody, new Dictionary<string, string> { ["x-webhook-timestamp"] = ts, ["x-webhook-signature"] = GatewaySignatures.CashfreeWebhook(ts, cfBody, "cfsecret") });
        Assert.True(ok.SignatureValid);
        Assert.Equal(WebhookKind.PaymentCaptured, ok.Kind);
        Assert.Equal(500m, ok.Amount);
        var replay = cf.ParseWebhook(cfCreds, cfBody, new Dictionary<string, string> { ["x-webhook-timestamp"] = (long.Parse(ts) + 1).ToString(), ["x-webhook-signature"] = GatewaySignatures.CashfreeWebhook(ts, cfBody, "cfsecret") });
        Assert.False(replay.SignatureValid);
    }

    // ---------------------------------------------------------------- orders and permissions

    [Fact]
    public async Task Order_amount_comes_from_the_server_and_only_permitted_parents_can_pay()
    {
        var sid = await NewChildAsync();
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var opts = await Ok<PayOptions>(parent.GetAsync($"/api/v1/payments/options?studentId={sid}"));
        Assert.True(opts.Enabled && opts.CanPay && opts.TestMode);
        Assert.Equal(PaymentGateway.Razorpay, opts.Gateway);
        Assert.Equal(4, opts.Groups.Count);
        Assert.Equal(opts.Outstanding, opts.Groups.Sum(g => g.Amount));
        Assert.Contains(opts.Groups, g => g.SuggestedByDefault);

        // Paying for two installments: the amount is what the server says they cost.
        var two = opts.Groups.Take(2).SelectMany(g => g.DemandIds).ToList();
        var start = await Ok<CheckoutStart>(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(sid, two), J));
        Assert.Equal(opts.Groups.Take(2).Sum(g => g.Amount), start.Amount);
        Assert.StartsWith("http://localhost:5080/pay/", start.CheckoutUrl);
        Assert.True(start.ExpiresAt > DateTime.UtcNow.AddMinutes(20));
        var txn = await InSchoolAsync(db => db.PaymentTransactions.AsNoTracking().FirstAsync(t => t.Id == start.TransactionId));
        Assert.True(txn.IsTestMode);
        Assert.NotNull(txn.CheckoutTokenHash);
        Assert.DoesNotContain(start.CheckoutUrl.Split('/').Last(), txn.CheckoutTokenHash!);   // only the hash is stored

        // Same selection again → the open order is reused (no duplicate gateway orders), with a fresh link.
        var again = await Ok<CheckoutStart>(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(sid, two), J));
        Assert.Equal(start.TransactionId, again.TransactionId);
        Assert.NotEqual(start.CheckoutUrl, again.CheckoutUrl);

        // Another student's dues, someone else's child, and people who can't pay.
        var other = await NewChildAsync();
        var otherDemand = (await Ok<PayOptions>(parent.GetAsync($"/api/v1/payments/options?studentId={other}"))).Groups[0].DemandIds;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(sid, otherDemand), J)));
        var stranger = await InSchoolAsync(async db =>
        {
            var me = await db.Users.IgnoreQueryFilters().Where(u => u.Email == "parent@demo-school.in").Select(u => u.Id).FirstAsync();
            var mine = db.ParentStudentMappings.Where(m => m.Parent.UserId == me).Select(m => m.StudentId);
            return await db.Students.Where(s => !mine.Contains(s.Id)).Select(s => s.Id).FirstAsync();
        });
        Assert.Contains(await Status(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(stranger, null), J)), new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, await Status(teacher.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(sid, null), J)));
        var noPay = await NewChildAsync(canPay: false);
        var np = await Ok<PayOptions>(parent.GetAsync($"/api/v1/payments/options?studentId={noPay}"));
        Assert.False(np.CanPay);
        Assert.Equal(HttpStatusCode.Forbidden, await Status(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(noPay, null), J)));
    }

    // ---------------------------------------------------------------- verify, webhook, race

    [Fact]
    public async Task Verify_checks_the_signature_then_records_one_receipt()
    {
        var sid = await NewChildAsync();
        var (parent, start, txn) = await OrderAsync(sid);
        var (pid, sig) = Sim.Complete(PaymentGateway.Razorpay, Rzp, txn.GatewayOrderId, true);

        // Tampered signature, or a signature for a different order.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, txn.GatewayOrderId, "00" + sig![2..]), J)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, "order_other", sig), J)));
        Assert.Equal(0, await ReceiptsForAsync(txn.Id));

        var res = await Ok<TransactionResult>(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, txn.GatewayOrderId, sig), J));
        Assert.Equal(PaymentStatus.Success, res.Status);
        Assert.Equal(start.Amount, res.Amount);
        Assert.StartsWith("RCT/", res.ReceiptNumber);
        Assert.False(res.NeedsReview);
        var again = await Ok<TransactionResult>(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, txn.GatewayOrderId, sig), J));
        Assert.Equal(res.ReceiptNumber, again.ReceiptNumber);
        Assert.Equal(1, await ReceiptsForAsync(txn.Id));

        var payment = await InSchoolAsync(db => db.FeePayments.AsNoTracking().FirstAsync(p => p.PaymentTransactionId == txn.Id));
        Assert.Equal(PaymentMode.Razorpay, payment.Mode);
        Assert.Equal(pid, payment.InstrumentNumber);
        Assert.Equal(sid, payment.StudentId);
        await AssertLedgerBalancedAsync(sid);

        var mine = await Ok<List<MyTransaction>>(parent.GetAsync($"/api/v1/payments/my?studentId={sid}"));
        Assert.Contains(mine, m => m.Id == txn.Id && m.Status == PaymentStatus.Success && m.ReceiptNumber == res.ReceiptNumber);
    }

    [Fact]
    public async Task Webhooks_are_verified_idempotent_and_race_safe_with_verify()
    {
        var sid = await NewChildAsync();
        var opts = await Ok<PayOptions>((await api.ClientForAsync(Demo, "parent@demo-school.in")).GetAsync($"/api/v1/payments/options?studentId={sid}"));

        // Webhook first (parent closed the browser), then the same delivery again.
        var (_, _, t1) = await OrderAsync(sid, opts.Groups[0].DemandIds);
        var (p1, _) = Sim.Complete(PaymentGateway.Razorpay, Rzp, t1.GatewayOrderId, true);
        var hook = Sim.Webhook(PaymentGateway.Razorpay, Rzp, t1.GatewayOrderId, p1, true);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(hook.Body, hook.Headers)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(hook.Body, hook.Headers)).StatusCode);
        Assert.Equal(1, await ReceiptsForAsync(t1.Id));
        var events = await InSchoolAsync(db => db.PaymentGatewayEvents.Where(e => e.PayloadJson.Contains(t1.GatewayOrderId)).ToListAsync());
        Assert.Single(events);
        Assert.NotNull(events[0].ProcessedAt);
        Assert.Equal("webhook", (await InSchoolAsync(db => db.PaymentTransactions.FirstAsync(t => t.Id == t1.Id))).SettledVia);

        // Verify and webhook arriving together → still one receipt.
        var (parent, _, t2) = await OrderAsync(sid, opts.Groups[1].DemandIds);
        var (p2, s2) = Sim.Complete(PaymentGateway.Razorpay, Rzp, t2.GatewayOrderId, true);
        var hook2 = Sim.Webhook(PaymentGateway.Razorpay, Rzp, t2.GatewayOrderId, p2, true);
        var results = await Task.WhenAll(
            parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(t2.Id, p2, t2.GatewayOrderId, s2), J),
            PostWebhookAsync(hook2.Body, hook2.Headers),
            parent.PostAsync($"/api/v1/payments/transactions/{t2.Id}/check", null));
        Assert.All(results, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
        Assert.Equal(1, await ReceiptsForAsync(t2.Id));
        await AssertLedgerBalancedAsync(sid);

        // Forged and misaddressed deliveries.
        var forged = await PostWebhookAsync(hook2.Body.Replace(p2, "pay_forged"), hook2.Headers.ToDictionary(k => k.Key, k => k.Key.Contains("event") ? "evt_forged_1" : k.Value));
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostWebhookAsync(hook.Body, hook.Headers, school: "NOPE")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostWebhookAsync(hook.Body, hook.Headers, gateway: "paypal")).StatusCode);
        Assert.True(await InSchoolAsync(db => db.PaymentGatewayEvents.AnyAsync(e => e.PayloadJson.Contains("pay_forged") && !e.SignatureValid && e.EventId.StartsWith("invalid:") && e.ProcessedAt == null)));
    }

    [Fact]
    public async Task A_failed_payment_leaves_the_dues_open()
    {
        var sid = await NewChildAsync();
        var (parent, _, txn) = await OrderAsync(sid);
        var before = await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == sid).SumAsync(d => d.PaidAmount));
        var (pid, _) = Sim.Complete(PaymentGateway.Razorpay, Rzp, txn.GatewayOrderId, false);
        var hook = Sim.Webhook(PaymentGateway.Razorpay, Rzp, txn.GatewayOrderId, pid, false);
        Assert.True((await PostWebhookAsync(hook.Body, hook.Headers)).IsSuccessStatusCode);
        var res = await Ok<TransactionResult>(parent.PostAsync($"/api/v1/payments/transactions/{txn.Id}/check", null));
        Assert.Equal(PaymentStatus.Failed, res.Status);
        Assert.Null(res.ReceiptNumber);
        Assert.Contains("declined", res.Message);
        Assert.Equal(0, await ReceiptsForAsync(txn.Id));
        Assert.Equal(before, await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == sid).SumAsync(d => d.PaidAmount)));

        // The parent can start a fresh attempt for the same dues.
        var retry = await Ok<CheckoutStart>(parent.PostAsJsonAsync("/api/v1/payments/orders", new CreateOrderRequest(sid, null), J));
        Assert.NotEqual(txn.Id, retry.TransactionId);
        await AssertLedgerBalancedAsync(sid);
    }

    // ---------------------------------------------------------------- overpayment review

    [Fact]
    public async Task Paying_online_for_dues_already_paid_keeps_an_advance_for_review()
    {
        var sid = await NewChildAsync();
        var (parent, start, txn) = await OrderAsync(sid);

        // Meanwhile the same dues are paid at the counter.
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        var shift = await cashier.GetAsync("/api/v1/fees/shifts/current");
        var body = await shift.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body) || body == "null" || body.Contains("\"closedAt\":\"")) await Ok<ShiftView>(cashier.PostAsJsonAsync("/api/v1/fees/shifts", new OpenShiftRequest(1000), J));
        var demands = await InSchoolAsync(db => db.PaymentTransactions.Where(t => t.Id == txn.Id).Select(t => t.DemandIdsJson).FirstAsync());
        var ids = System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(demands)!;
        await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments",
            new CollectRequest(start.Amount, PaymentMode.Cash, null, null, ids, null, Guid.NewGuid().ToString("N")), J));

        var (pid, sig) = Sim.Complete(PaymentGateway.Razorpay, Rzp, txn.GatewayOrderId, true);
        var res = await Ok<TransactionResult>(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, txn.GatewayOrderId, sig), J));
        Assert.Equal(PaymentStatus.Success, res.Status);
        Assert.True(res.NeedsReview);
        Assert.NotNull(res.ReceiptNumber);   // the parent still gets a receipt for money received
        await AssertLedgerBalancedAsync(sid);

        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var list = await Ok<PagedResult<TransactionListItem>>(acc.GetAsync("/api/v1/payments/transactions?needsReview=true&pageSize=100"));
        var row = Assert.Single(list.Items, i => i.Id == txn.Id);
        Assert.Equal(start.Amount, row.Unallocated);
        var summary = await Ok<OnlineSummary>(acc.GetAsync("/api/v1/payments/summary"));
        Assert.True(summary.NeedsReview >= 1);

        Assert.Equal(HttpStatusCode.BadRequest, await Status(acc.PostAsJsonAsync($"/api/v1/payments/transactions/{txn.Id}/review", new ReviewRequest("keep", "x"), J)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(parent.PostAsJsonAsync($"/api/v1/payments/transactions/{txn.Id}/review", new ReviewRequest("dismiss", "x"), J)));

        // Apply the advance to the next installment.
        var openBefore = await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == sid && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid)).SumAsync(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount));
        Assert.True(openBefore > 0 && openBefore < start.Amount, $"open {openBefore}");
        var reviewed = await Ok<TransactionListItem>(cashier.PostAsJsonAsync($"/api/v1/payments/transactions/{txn.Id}/review", new ReviewRequest("apply", "Parent asked to adjust against next quarter"), J));
        Assert.False(reviewed.NeedsReview);
        Assert.Equal(start.Amount - openBefore, reviewed.Unallocated);
        await AssertLedgerBalancedAsync(sid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/payments/transactions/{txn.Id}/review", new ReviewRequest("dismiss", "again"), J)));
    }

    // ---------------------------------------------------------------- refunds through the gateway

    private async Task<(Guid Student, Guid PaymentId, decimal Amount)> PaidOnlineAsync()
    {
        var sid = await NewChildAsync();
        var (parent, start, txn) = await OrderAsync(sid);
        var (pid, sig) = Sim.Complete(PaymentGateway.Razorpay, Rzp, txn.GatewayOrderId, true);
        await Ok<TransactionResult>(parent.PostAsJsonAsync("/api/v1/payments/verify", new VerifyRequest(txn.Id, pid, txn.GatewayOrderId, sig), J));
        var paymentId = await InSchoolAsync(db => db.FeePayments.Where(p => p.PaymentTransactionId == txn.Id).Select(p => p.Id).FirstAsync());
        return (sid, paymentId, start.Amount);
    }

    private async Task<RefundView> ApprovedRefundAsync(Guid paymentId, decimal amount)
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var principal = await api.ClientForAsync(Demo, "principal@demo-school.in");
        var r = await Ok<RefundView>(acc.PostAsJsonAsync("/api/v1/fees/refunds", new RequestRefundRequest(paymentId, amount, RefundReason.Duplicate, "Paid twice", false), J));
        return await Ok<RefundView>(principal.PostAsync($"/api/v1/fees/refunds/{r.Id}/approve", null));
    }

    [Fact]
    public async Task Refunds_of_online_payments_go_back_through_the_gateway()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");

        // Instant success.
        var (s1, pay1, amt1) = await PaidOnlineAsync();
        var r1 = await ApprovedRefundAsync(pay1, 500);
        var done = await Ok<RefundView>(acc.PostAsJsonAsync($"/api/v1/fees/refunds/{r1.Id}/complete", new CompleteRefundRequest(PaymentMode.Cash, null), J));
        Assert.Equal(RefundStatus.Completed, done.Status);
        Assert.Equal(PaymentMode.Razorpay, done.RefundMode);           // mode follows the original payment, not the form
        Assert.StartsWith("rfnd_sim", done.RefundReference);
        await AssertLedgerBalancedAsync(s1);

        // Pending at the gateway → processing → the refund webhook confirms it.
        var (s2, pay2, _) = await PaidOnlineAsync();
        var r2 = await ApprovedRefundAsync(pay2, 700);
        Sim.NextRefundStatus = "pending";
        var processing = await Ok<RefundView>(acc.PostAsJsonAsync($"/api/v1/fees/refunds/{r2.Id}/complete", new CompleteRefundRequest(PaymentMode.Cash, null), J));
        Assert.Equal(RefundStatus.Processing, processing.Status);
        Assert.Equal(processing.Status, (await Ok<RefundView>(acc.PostAsync($"/api/v1/fees/refunds/{r2.Id}/check", null))).Status);
        var rh = Sim.RefundWebhook(PaymentGateway.Razorpay, Rzp, processing.RefundReference!, true);
        Assert.True((await PostWebhookAsync(rh.Body, rh.Headers)).IsSuccessStatusCode);
        Assert.Equal(RefundStatus.Completed, (await Ok<List<RefundView>>(acc.GetAsync("/api/v1/fees/refunds"))).Single(r => r.Id == r2.Id).Status);
        await AssertLedgerBalancedAsync(s2);

        // Pending, then the bank fails it → the dues it had re-opened are paid again from the original payment.
        var (s3, pay3, _) = await PaidOnlineAsync();
        var paidBefore = await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == s3).SumAsync(d => d.PaidAmount));
        var r3 = await ApprovedRefundAsync(pay3, 900);
        Sim.NextRefundStatus = "pending";
        var p3 = await Ok<RefundView>(acc.PostAsJsonAsync($"/api/v1/fees/refunds/{r3.Id}/complete", new CompleteRefundRequest(PaymentMode.Cash, null), J));
        Assert.Equal(RefundStatus.Processing, p3.Status);
        Assert.Equal(paidBefore - 900, await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == s3).SumAsync(d => d.PaidAmount)));
        var fail = Sim.RefundWebhook(PaymentGateway.Razorpay, Rzp, p3.RefundReference!, false);
        Assert.True((await PostWebhookAsync(fail.Body, fail.Headers)).IsSuccessStatusCode);
        Assert.Equal(RefundStatus.Failed, (await Ok<List<RefundView>>(acc.GetAsync("/api/v1/fees/refunds"))).Single(r => r.Id == r3.Id).Status);
        Assert.Equal(paidBefore, await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == s3).SumAsync(d => d.PaidAmount)));
        await AssertLedgerBalancedAsync(s3);

        // The same refund webhook delivered again changes nothing.
        Assert.True((await PostWebhookAsync(fail.Body, fail.Headers)).IsSuccessStatusCode);
        Assert.Equal(paidBefore, await InSchoolAsync(db => db.FeeDemands.Where(d => d.StudentId == s3).SumAsync(d => d.PaidAmount)));
    }

    // ---------------------------------------------------------------- reconciliation

    [Fact]
    public async Task Settlement_reports_are_matched_against_recorded_payments()
    {
        var (_, payA, amtA) = await PaidOnlineAsync();
        var (_, payB, amtB) = await PaidOnlineAsync();
        var refs = await InSchoolAsync(db => db.FeePayments.Where(p => p.Id == payA || p.Id == payB).ToDictionaryAsync(p => p.Id, p => p.InstrumentNumber!));
        var csv = "Payment ID,Type,Amount,Fee,Tax,Settlement ID,Settled At\n" +
                  $"{refs[payA]},payment,{amtA * 100},{amtA * 2},{amtA * 0.36m},setl_t1,2026-12-01\n" +   // in paise
                  $"{refs[payB]},payment,{(amtB - 1) * 100},0,0,setl_t1,2026-12-01\n" +
                  "pay_unknown_1,payment,100000,0,0,setl_t1,2026-12-01\n" +
                  "\"quoted, bad row\",payment,abc,0,0,setl_t1,2026-12-01\n";
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        async Task<ReconImportResult> Import()
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent("Razorpay"), "gateway" },
                { new StringContent("true"), "amountsInPaise" },
                { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)) { Headers = { ContentType = new MediaTypeHeaderValue("text/csv") } }, "file", "settlement.csv" }
            };
            return await Ok<ReconImportResult>(acc.PostAsync("/api/v1/payments/reconciliation/import", form));
        }
        var res = await Import();
        Assert.Equal((1, 1, 1), (res.Matched, res.Mismatched, res.Unmatched));
        Assert.Single(res.Problems);

        var rows = (await Ok<PagedResult<ReconRow>>(acc.GetAsync("/api/v1/payments/reconciliation?pageSize=200"))).Items;
        var a = rows.Single(r => r.GatewayPaymentId == refs[payA]);
        Assert.Equal(ReconciliationStatus.Matched, a.Status);
        Assert.Equal(amtA, a.GatewayAmount);
        Assert.Equal(amtA * 0.02m, a.GatewayFee);
        var b = rows.Single(r => r.GatewayPaymentId == refs[payB]);
        Assert.Equal(ReconciliationStatus.Mismatch, b.Status);
        Assert.Equal(amtB, b.SchoolRecordedAmount);

        var resolved = await Ok<ReconRow>(acc.PostAsJsonAsync($"/api/v1/payments/reconciliation/{b.Id}/resolve", new ReasonRequest("Gateway short-settled; raised a ticket"), J));
        Assert.Equal(ReconciliationStatus.Resolved, resolved.Status);

        // Importing the same file again updates rows in place and leaves resolved ones alone.
        var again = await Import();
        Assert.Equal(res.Skipped + 1, again.Skipped);   // the resolved row is left alone
        var rows2 = (await Ok<PagedResult<ReconRow>>(acc.GetAsync("/api/v1/payments/reconciliation?pageSize=200"))).Items;
        Assert.Equal(rows.Count, rows2.Count);
        Assert.Equal(ReconciliationStatus.Resolved, rows2.Single(r => r.Id == b.Id).Status);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, await Status(teacher.GetAsync("/api/v1/payments/reconciliation")));
    }

    // ---------------------------------------------------------------- gateway settings and the hosted page

    [Fact]
    public async Task Gateway_secrets_are_write_only_and_live_mode_needs_real_keys()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var raw = await (await admin.GetAsync("/api/v1/payments/gateways")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("sim_rzp_secret", raw);
        Assert.DoesNotContain("webhook_secret", raw);
        var list = System.Text.Json.JsonSerializer.Deserialize<List<GatewayConfigView>>(raw, J)!;
        var rzp = list.Single(g => g.Gateway == PaymentGateway.Razorpay);
        Assert.True(rzp.IsDefault && rzp.HasWebhookSecret);
        Assert.EndsWith("/api/v1/payments/webhooks/razorpay/DEMO", rzp.WebhookUrl);

        var stored = await InSchoolAsync(db => db.PaymentGatewayConfigs.AsNoTracking().FirstAsync(c => c.Gateway == PaymentGateway.Razorpay));
        Assert.DoesNotContain("sim_rzp_secret", stored.EncryptedSecret);   // encrypted at rest

        // Simulator keys can't go live; live Razorpay keys must be rzp_live_…; a blank secret keeps the stored one.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(admin.PutAsJsonAsync("/api/v1/payments/gateways/Razorpay", new SaveGatewayConfigRequest(true, true, false, "sim_rzp_demo", null, null), J)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(admin.PutAsJsonAsync("/api/v1/payments/gateways/Razorpay", new SaveGatewayConfigRequest(true, true, false, "rzp_test_abc", "x", null), J)));
        var saved = await Ok<List<GatewayConfigView>>(admin.PutAsJsonAsync("/api/v1/payments/gateways/Razorpay", new SaveGatewayConfigRequest(true, true, true, "sim_rzp_demo", null, null), J));
        Assert.True(saved.Single(g => g.Gateway == PaymentGateway.Razorpay).HasWebhookSecret);
        var tested = await Ok<List<GatewayConfigView>>(admin.PostAsync("/api/v1/payments/gateways/Razorpay/test", null));
        Assert.StartsWith("OK", tested.Single(g => g.Gateway == PaymentGateway.Razorpay).LastTestResult);

        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, await Status(acc.PutAsJsonAsync("/api/v1/payments/gateways/Razorpay", new SaveGatewayConfigRequest(true, true, true, "sim_rzp_demo", null, null), J)));
    }

    [Fact]
    public async Task Hosted_checkout_page_is_token_guarded()
    {
        var sid = await NewChildAsync();
        var (_, start, txn) = await OrderAsync(sid);
        var path = new Uri(start.CheckoutUrl).AbsolutePath;
        var anon = api.CreateClient();
        var page = await anon.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var csp = string.Join(";", page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("nonce-", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains(start.Amount.ToString("N0", new System.Globalization.CultureInfo("en-IN")), html);
        Assert.DoesNotContain("sim_rzp_secret", html);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/pay/not-a-real-token")).StatusCode);

        var sim = await Ok<Dictionary<string, string>>(anon.PostAsync(path + "/simulate?success=true", null));
        var res = await Ok<TransactionResult>(anon.PostAsJsonAsync(path + "/verify", new VerifyRequest(txn.Id, sim["paymentId"], sim["orderId"], sim["signature"]), J));
        Assert.Equal(PaymentStatus.Success, res.Status);
        var status = await Ok<TransactionResult>(anon.GetAsync(path + "/status"));
        Assert.Equal(res.ReceiptNumber, status.ReceiptNumber);

        // The verify endpoint can't be pointed at another transaction with this token.
        var (_, _, other) = await OrderAsync(await NewChildAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync(path + "/verify", new VerifyRequest(other.Id, null, null, null), J)).StatusCode);
    }
}
