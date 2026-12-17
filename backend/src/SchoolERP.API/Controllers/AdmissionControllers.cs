using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SchoolERP.API.Security;
using SchoolERP.Application.Admissions;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.API.Controllers;

using P = PermissionCatalog.Codes;

/// <summary>The admission desk (admissions.manage; enrolling also needs students.manage).</summary>
[ApiController]
[Route("api/v1/admissions")]
[Authorize(Policies.SchoolMember)]
[HasPermission(P.AdmissionsManage)]
public class AdmissionsController(AdmissionOfficeService office, EnquiryService enquiries, AdmissionSettingsService settings, AdmissionAccess access) : ControllerBase
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("summary")]
    public Task<AdmissionSummary> Summary([FromQuery] Guid? sessionId, CancellationToken ct) => office.SummaryAsync(sessionId, ct);

    [HttpGet("sessions")]
    public Task<IReadOnlyList<AdmissionSessionOption>> Sessions(CancellationToken ct) => office.SessionsAsync(ct);

    [HttpGet("settings")]
    public async Task<AdmissionSettings> Settings(CancellationToken ct) { access.EnsureManage(); return await settings.GetAsync(ct); }

    [HttpPut("settings")]
    public async Task<AdmissionSettings> SaveSettings(AdmissionSettings req, CancellationToken ct) { access.EnsureManage(); return await settings.SaveAsync(req, ct); }

    // ----- applications -----

    [HttpGet("applications")]
    public Task<PagedResult<ApplicationListItem>> List([FromQuery] ApplicationQuery q, CancellationToken ct) => office.ListAsync(q, ct);

    [HttpGet("applications/export")]
    public async Task<IActionResult> Export([FromQuery] ApplicationQuery q, CancellationToken ct) => File(await office.ExportAsync(q, ct), Xlsx, "admission-applications.xlsx");

    [HttpGet("applications/{id:guid}")]
    public Task<ApplicationDetail> Get(Guid id, CancellationToken ct) => office.GetAsync(id, ct);

    [HttpPost("applications")]
    public Task<ApplicationDetail> Create(OfficeApplicationRequest req, CancellationToken ct) => office.CreateAsync(req, ct);

    [HttpPut("applications/{id:guid}")]
    public Task<ApplicationDetail> Update(Guid id, UpdateApplicationRequest req, CancellationToken ct) => office.UpdateAsync(id, req, ct);

    [HttpPost("applications/{id:guid}/decision")]
    public Task<ApplicationDetail> Decide(Guid id, DecisionRequest req, CancellationToken ct) => office.DecideAsync(id, req, ct);

    [HttpPut("applications/{id:guid}/interview")]
    public Task<ApplicationDetail> Interview(Guid id, InterviewRequest req, CancellationToken ct) => office.InterviewAsync(id, req, ct);

    [HttpPost("applications/{id:guid}/notes")]
    public Task<ApplicationDetail> Note(Guid id, NoteRequest req, CancellationToken ct) => office.NoteAsync(id, req, ct);

    [HttpPost("applications/{id:guid}/tracking-code")]
    public Task<ApplicationDetail> NewCode(Guid id, CancellationToken ct) => office.ResendCodeAsync(id, ct);

    [HttpPost("applications/{id:guid}/documents"), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ApplicationDetail> Upload(Guid id, [FromForm] string documentType, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await office.UploadAsync(id, documentType, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpPut("applications/{id:guid}/documents/{documentId:guid}")]
    public Task<ApplicationDetail> ReviewDocument(Guid id, Guid documentId, DocumentReviewRequest req, CancellationToken ct) => office.ReviewDocumentAsync(id, documentId, req, ct);

    [HttpPost("applications/{id:guid}/fee")]
    public Task<ApplicationDetail> RecordFee(Guid id, CounterFeeRequest req, CancellationToken ct) => office.RecordFeeAsync(id, req, ct);

    [HttpPut("applications/{id:guid}/fee-waiver")]
    public Task<ApplicationDetail> Waive(Guid id, WaiveFeeRequest req, CancellationToken ct) => office.WaiveFeeAsync(id, req, ct);

    [HttpPost("applications/{id:guid}/payments/{paymentId:guid}/check")]
    public Task<ApplicationDetail> CheckPayment(Guid id, Guid paymentId, CancellationToken ct) => office.CheckPaymentAsync(id, paymentId, ct);

    [HttpGet("applications/{id:guid}/sections")]
    public Task<IReadOnlyList<SectionChoice>> Sections(Guid id, CancellationToken ct) => office.SectionsAsync(id, ct);

    [HttpPost("applications/{id:guid}/enrol")]
    public Task<EnrolResult> Enrol(Guid id, EnrolRequest req, CancellationToken ct) => office.EnrolAsync(id, req, ct);

    [HttpPut("waitlist")]
    public Task<IReadOnlyList<ApplicationListItem>> Waitlist(WaitlistOrderRequest req, CancellationToken ct) => office.ReorderWaitlistAsync(req, ct);

    // ----- enquiries -----

    [HttpGet("enquiries")]
    public Task<PagedResult<EnquiryView>> Enquiries([FromQuery] EnquiryQuery q, CancellationToken ct) => enquiries.ListAsync(q, ct);

    [HttpGet("enquiries/export")]
    public async Task<IActionResult> ExportEnquiries(CancellationToken ct) => File(await enquiries.ExportAsync(ct), Xlsx, "admission-enquiries.xlsx");

    [HttpGet("enquiries/{id:guid}")]
    public Task<EnquiryView> Enquiry(Guid id, CancellationToken ct) => enquiries.GetAsync(id, ct);

    [HttpPost("enquiries")]
    public Task<EnquiryView> CreateEnquiry(SaveEnquiryRequest req, CancellationToken ct) => enquiries.CreateAsync(req, ct);

    [HttpPut("enquiries/{id:guid}")]
    public Task<EnquiryView> UpdateEnquiry(Guid id, SaveEnquiryRequest req, CancellationToken ct) => enquiries.UpdateAsync(id, req, ct);

    [HttpPost("enquiries/{id:guid}/follow-up")]
    public Task<EnquiryView> FollowUp(Guid id, FollowUpRequest req, CancellationToken ct) => enquiries.FollowUpAsync(id, req, ct);

    [HttpDelete("enquiries/{id:guid}")]
    public async Task<IActionResult> DeleteEnquiry(Guid id, CancellationToken ct) { await enquiries.DeleteAsync(id, ct); return NoContent(); }
}

/// <summary>
/// The public admission portal API of one school, addressed by its school code. No login: families are identified only by their
/// application number plus tracking code (sent in the request body, never in the URL). Rate limited per IP; wrong codes lock the application.
/// </summary>
[ApiController]
[Route("api/v1/public/admissions/{school}")]
[AllowAnonymous]
public class PublicAdmissionsController(SchoolContextRunner runner) : ControllerBase
{
    private async Task<Guid?> SchoolAsync(string school, CancellationToken ct) =>
        await runner.SystemAsync(sp => PublicAdmissionService.SchoolIdAsync(sp.GetRequiredService<AppDbContext>(), school, ct));

    private async Task<IActionResult> Run<T>(string school, Func<PublicAdmissionService, Task<T>> work, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var id = await SchoolAsync(school, ct);
        if (id is null) return NotFound(new { title = "School not found." });
        return Ok(await runner.RunAsync(id.Value, null, sp => work(sp.GetRequiredService<PublicAdmissionService>())));
    }

    [HttpGet, EnableRateLimiting(RateLimits.PublicRead)]
    public Task<IActionResult> Info(string school, CancellationToken ct) => Run(school, s => s.InfoAsync(ct), ct);

    [HttpGet("logo"), EnableRateLimiting(RateLimits.PublicRead)]
    public async Task<IActionResult> Logo(string school, CancellationToken ct)
    {
        var id = await SchoolAsync(school, ct);
        if (id is null) return NotFound();
        var file = await runner.RunAsync(id.Value, null, async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var logo = await db.Schools.Select(s => s.LogoFileId).FirstAsync(ct);
            if (!Guid.TryParse(logo, out var fid)) return null;
            var row = await db.FileAttachments.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fid, ct);
            if (row is null || !row.ContentType.StartsWith("image/")) return null;
            var stream = await sp.GetRequiredService<IFileStorage>().OpenReadAsync(row.StorageKey, ct);
            return stream is null ? null : new { Stream = stream, row.ContentType };
        });
        if (file is null) return NotFound();
        Response.Headers["Cache-Control"] = "public, max-age=3600";
        return File(file.Stream, file.ContentType);
    }

    [HttpPost("applications"), EnableRateLimiting(RateLimits.PublicWrite), RequestSizeLimit(64_000)]
    public Task<IActionResult> Apply(string school, PublicApplicationRequest req, CancellationToken ct) => Run(school, s => s.ApplyAsync(req, ct), ct);

    [HttpPost("enquiries"), EnableRateLimiting(RateLimits.PublicWrite), RequestSizeLimit(16_000)]
    public async Task<IActionResult> Enquire(string school, PublicEnquiryRequest req, CancellationToken ct)
    {
        var r = await Run(school, async s => { await s.EnquireAsync(req, ct); return new { ok = true }; }, ct);
        return r is OkObjectResult ? Accepted(new { ok = true }) : r;
    }

    [HttpPost("track"), EnableRateLimiting(RateLimits.PublicWrite)]
    public Task<IActionResult> Track(string school, TrackRequest req, CancellationToken ct) => Run(school, s => s.TrackAsync(req, ct), ct);

    [HttpPost("track/documents"), EnableRateLimiting(RateLimits.PublicWrite), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload(string school, [FromForm] string applicationNumber, [FromForm] string code, [FromForm] string documentType, IFormFile file, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(applicationNumber) || string.IsNullOrWhiteSpace(code) || applicationNumber.Length > 30 || code.Length > 20)
            return BadRequest(new { title = "Enter the application number and tracking code." });
        await using var stream = file.OpenReadStream();
        return await Run(school, s => s.UploadAsync(new TrackRequest(applicationNumber, code), documentType, stream, file.FileName, file.ContentType, file.Length, ct), ct);
    }

    [HttpPost("track/pay"), EnableRateLimiting(RateLimits.PublicWrite)]
    public Task<IActionResult> Pay(string school, TrackRequest req, CancellationToken ct) => Run(school, s => s.PayAsync(req, ct), ct);

    [HttpPost("track/withdraw"), EnableRateLimiting(RateLimits.PublicWrite)]
    public Task<IActionResult> Withdraw(string school, TrackRequest req, CancellationToken ct) => Run(school, s => s.WithdrawAsync(req, ct), ct);

    /// <summary>Always 202, whether or not the number and mobile matched (nothing to learn from the answer).</summary>
    [HttpPost("resend-code"), EnableRateLimiting(RateLimits.PublicWrite)]
    public async Task<IActionResult> Resend(string school, ResendCodeRequest req, CancellationToken ct)
    {
        var id = await SchoolAsync(school, ct);
        if (id is not null) await runner.RunAsync(id.Value, null, async sp => { await sp.GetRequiredService<PublicAdmissionService>().ResendCodeAsync(req, ct); return true; });
        return Accepted(new { ok = true });
    }
}

/// <summary>Hosted checkout for the application fee (same page as school fees; authorised by the one-time checkout token).</summary>
[ApiController]
[Route("apply-pay")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class AdmissionCheckoutController(SchoolContextRunner runner, ISecretHasher hasher, AdmissionOptions admission, IServiceProvider root) : ControllerBase
{
    private const string Base = "/apply-pay/";

    private async Task<(Guid School, Guid Payment)?> ResolveAsync(string token, CancellationToken ct) =>
        await runner.SystemAsync(sp => AdmissionFeeService.ResolveTokenAsync(sp.GetRequiredService<AppDbContext>(), hasher, token, ct));

    private string Back(string schoolCode, string number) =>
        $"{admission.PortalBaseUrl.TrimEnd('/')}/apply/{Uri.EscapeDataString(schoolCode.ToLowerInvariant())}/track?n={Uri.EscapeDataString(number)}";

    [HttpGet("{token}")]
    public async Task<IActionResult> Page(string token, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return CheckoutPages.Html(Response, CheckoutPages.Shell(Response, "Link not valid", "<p>This payment link isn't valid. Start the payment again from your application page.</p>", null, null), 404);
        var (h, number, code) = await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<AdmissionFeeService>().HostedAsync(found.Value.Payment, ct));
        var back = Back(code, number);
        if (h.Status == PaymentStatus.Success) return CheckoutPages.Html(Response, CheckoutPages.Result(Response, h.TransactionId, true, $"₹{h.Amount:#,##0.##} paid. Receipt {h.ReceiptNumber}.", back));
        if (h.Expired) return CheckoutPages.Html(Response, CheckoutPages.Shell(Response, "Link expired", "<p>This payment link has expired. Start the payment again from your application page.</p>", back, null));
        return CheckoutPages.Html(Response, CheckoutPages.Checkout(Response, h, token, back, Base, "Application fee"));
    }

    [HttpGet("{token}/status")]
    public async Task<IActionResult> Status(string token, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        return Ok(await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<AdmissionFeeService>().ResultAsync(found.Value.Payment, ct)));
    }

    [HttpPost("{token}/verify")]
    public async Task<IActionResult> Verify(string token, VerifyRequest req, CancellationToken ct)
    {
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        if (req.TransactionId != Guid.Empty && req.TransactionId != found.Value.Payment) return BadRequest(new { title = "This link belongs to a different payment." });
        try { return Ok(await runner.RunAsync(found.Value.School, null, sp => sp.GetRequiredService<AdmissionFeeService>().VerifyAsync(found.Value.Payment, req, ct))); }
        catch (BusinessRuleException e) { return UnprocessableEntity(new { title = e.Message }); }
    }

    /// <summary>Cashfree returns the family here; the server asks Cashfree, then sends them back to their application page.</summary>
    [HttpGet("return/{paymentId:guid}")]
    public async Task<IActionResult> Return(Guid paymentId, CancellationToken ct)
    {
        var school = await runner.SystemAsync(sp => sp.GetRequiredService<AppDbContext>().AdmissionFeePayments.IgnoreQueryFilters().Where(p => p.Id == paymentId)
            .Select(p => (Guid?)p.SchoolId).FirstOrDefaultAsync(ct));
        if (school is null) return NotFound();
        var (res, number, code) = await runner.RunAsync(school.Value, null, async sp =>
        {
            var fees = sp.GetRequiredService<AdmissionFeeService>();
            var r = await fees.CheckAsync(paymentId, null, "status-check", ct);
            var h = await fees.HostedAsync(paymentId, ct);
            return (r, h.ApplicationNumber, h.SchoolCode);
        });
        var back = Back(code, number);
        return CheckoutPages.Html(Response, res.Status == PaymentStatus.Success ? CheckoutPages.Result(Response, paymentId, true, $"₹{res.Amount:#,##0.##} paid. Receipt {res.ReceiptNumber}.", back)
            : res.Status == PaymentStatus.Failed ? CheckoutPages.Result(Response, paymentId, false, res.Message ?? "The payment didn't go through.", back)
            : CheckoutPages.Result(Response, paymentId, false, "We're waiting for the bank to confirm. Your application page will show it as soon as it does; please don't pay again.", back, pending: true));
    }

    /// <summary>DEVELOPMENT ONLY: completes the order in the gateway simulator, then delivers the signed webhook like the gateway would.</summary>
    [HttpPost("{token}/simulate")]
    public async Task<IActionResult> Simulate(string token, [FromQuery] bool success, CancellationToken ct)
    {
        var sim = root.GetService<IGatewaySimulator>();
        if (sim is null) return NotFound();
        var found = await ResolveAsync(token, ct);
        if (found is null) return NotFound();
        var (school, paymentId) = found.Value;
        var info = await runner.RunAsync(school, null, async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var p = await db.AdmissionFeePayments.AsNoTracking().FirstAsync(x => x.Id == paymentId, ct);
            var cfgs = sp.GetRequiredService<GatewayConfigService>();
            var creds = cfgs.Credentials((await cfgs.ForAsync(p.Gateway, ct))!);
            if (!creds.UseSimulator) throw new BusinessRuleException("This payment uses real gateway keys.");
            var (gatewayPaymentId, signature) = sim.Complete(p.Gateway, creds, p.GatewayOrderId!, success);
            var hook = sim.Webhook(p.Gateway, creds, p.GatewayOrderId!, gatewayPaymentId, success);
            return (p.Gateway, OrderId: p.GatewayOrderId!, gatewayPaymentId, signature, hook);
        });
        _ = Task.Run(async () =>
        {
            await Task.Delay(400);
            try { await runner.RunAsync(school, null, sp => sp.GetRequiredService<OnlinePaymentService>().HandleWebhookAsync(info.Gateway, info.hook.Body, info.hook.Headers, CancellationToken.None)); }
            catch { /* verify or the status job records it anyway */ }
        }, CancellationToken.None);
        return Ok(new { paymentId = info.gatewayPaymentId, orderId = info.OrderId, signature = info.signature });
    }
}
