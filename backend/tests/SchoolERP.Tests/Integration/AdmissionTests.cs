using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Admissions;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 14 online admission against the demo school: portal open for 2027-28 (Nursery 20 seats age 3, LKG 3 seats all offered with two
/// waitlisted, Class 1 age 6, …), ₹500 fee, demo application APP/2027/0001 with code DEMOK-IDS27.
/// </summary>
public class AdmissionTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private const string Portal = "/api/v1/public/admissions/demo";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static async Task<(HttpStatusCode Code, string Body)> Fail(Task<HttpResponseMessage> call)
    {
        var res = await call;
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private async Task<T> InSchoolAsync<T>(Func<ScopeExtensions.SchoolScope, Task<T>> work)
    {
        Guid school;
        using (var scope = api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            school = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        }
        using var s = api.Services.CreateScopeForSchool(school);
        return await work(s);
    }

    private static ApplicationForm Form(string first, string last, DateOnly dob, string mobile, string? motherMobile = null) =>
        new(first, last, dob, Gender.Female, "A+", null, null, "Hindi", "House 5, Sector 9", "Panchkula", "134109", null, null, null, null, null,
        [
            new ApplicantParent("Mother", $"Mother of {first}", mobile, $"{first.ToLower()}.family@example.in", "Doctor", null, true),
            new ApplicantParent("Father", $"Father of {first}", motherMobile, null, "Engineer", null, false)
        ], "en");

    private async Task<PortalInfo> InfoAsync() => await Ok<PortalInfo>(api.CreateClient().GetAsync(Portal));

    private static DateOnly AgeFor(PortalInfo info, int years, int daysOlder = 40) => info.AgeAsOn.AddYears(-years).AddDays(-daysOlder);

    private async Task<ApplicationSubmitted> ApplyAsync(string cls, string first, int years, string mobile, string? second = null)
    {
        var info = await InfoAsync();
        var c = info.Classes.Single(x => x.Name == cls);
        return await Ok<ApplicationSubmitted>(api.CreateClient().PostAsJsonAsync($"{Portal}/applications",
            new PublicApplicationRequest(c.ClassId, Form(first, "Tester", AgeFor(info, years), mobile, second), true, null), J));
    }

    private async Task<Guid> AppIdAsync(string number) =>
        await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionApplications.Where(a => a.ApplicationNumber == number).Select(a => a.Id).FirstAsync());

    [Fact]
    public async Task Portal_apply_track_and_guard_rails()
    {
        var info = await InfoAsync();
        Assert.True(info.Open);
        Assert.Equal("2027-28", info.SessionName);
        Assert.Equal(500, info.ApplicationFee);
        Assert.True(info.Classes.Single(c => c.Name == "LKG").Full);
        Assert.Equal(3, info.Classes.Single(c => c.Name == "Nursery").MinAgeYears);
        Assert.Contains(info.Documents, d => d.Code == "birth_certificate" && d.Required);

        var anon = api.CreateClient();
        var class1 = info.Classes.Single(c => c.Name == "Class 1").ClassId;
        var ok = await Ok<ApplicationSubmitted>(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Meera", "Rao", AgeFor(info, 6), "9812300001"), true, null), J));
        Assert.Matches(@"^APP/2027/\d{4}$", ok.ApplicationNumber);
        Assert.Matches("^[A-Z2-9]{5}-[A-Z2-9]{5}$", ok.TrackingCode);
        Assert.Equal(500, ok.FeeDue);
        Assert.True(ok.Messaged);   // SMS simulator
        Assert.Contains("/apply/demo/track?n=", ok.TrackUrl);

        // The code works whatever the case or dashes; the number is case-insensitive too.
        var tracked = await Ok<TrackedApplication>(anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest(ok.ApplicationNumber.ToLower(), ok.TrackingCode.Replace("-", "").ToLower()), J));
        Assert.Equal(AdmissionStatus.Submitted, tracked.Status);
        Assert.Equal("Meera Rao", tracked.StudentName);
        Assert.False(tracked.FeePaid);
        Assert.True(tracked.CanPayOnline && tracked.CanUpload && tracked.CanWithdraw);
        Assert.Contains(tracked.Timeline, e => e.Kind == "submitted");
        Assert.DoesNotContain(tracked.Timeline, e => e.Kind == "message");   // office-only entries stay hidden

        // The office is told; the stored message never shows the code.
        var id = await AppIdAsync(ok.ApplicationNumber);
        Assert.True(await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.AnyAsync(n => n.Type == "ADMISSION_NEW" && n.Body.Contains(ok.ApplicationNumber))));
        var logged = await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionActivities.Where(a => a.AdmissionApplicationId == id && a.Kind == "message").Select(a => a.Text).ToListAsync());
        Assert.All(logged, t => Assert.DoesNotContain(ok.TrackingCode, t));
        Assert.NotEqual(ok.TrackingCode, await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionApplications.Where(a => a.Id == id).Select(a => a.TrackingToken).FirstAsync()));

        // Guard rails: duplicate, age, class not open, honeypot, missing declaration, unknown school.
        var dup = await Fail(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Meera", "Rao", AgeFor(info, 6), "9812300001"), true, null), J));
        Assert.Equal(HttpStatusCode.Conflict, dup.Code);
        Assert.Contains("Find my application", dup.Body);
        var young = await Fail(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Tiny", "Rao", AgeFor(info, 5), "9812300002"), true, null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, young.Code);
        Assert.Contains("at least 6 years", young.Body);
        var class2 = await InSchoolAsync(s => s.Get<AppDbContext>().Classes.Where(c => c.Name == "Class 2").Select(c => c.Id).FirstAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class2, Form("Two", "Rao", AgeFor(info, 7), "9812300003"), true, null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Bot", "Rao", AgeFor(info, 6), "9812300004"), true, "http://spam"), J))).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(anon.PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Nodecl", "Rao", AgeFor(info, 6), "9812300005"), false, null), J))).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(anon.GetAsync("/api/v1/public/admissions/nosuchschool"))).Code);

        // Withdraw by the family.
        var gone = await Ok<TrackedApplication>(anon.PostAsJsonAsync($"{Portal}/track/withdraw", new TrackRequest(ok.ApplicationNumber, ok.TrackingCode), J));
        Assert.Equal(AdmissionStatus.Withdrawn, gone.Status);
        Assert.False(gone.CanWithdraw);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(anon.PostAsJsonAsync($"{Portal}/track/withdraw", new TrackRequest(ok.ApplicationNumber, ok.TrackingCode), J))).Code);
    }

    [Fact]
    public async Task Wrong_codes_lock_the_application_until_a_new_code_is_issued()
    {
        var anon = api.CreateClient();
        var ok = await ApplyAsync("Nursery", "Lockie", 3, "9812300011");
        var wrong = await Fail(anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest(ok.ApplicationNumber, "AAAAA-AAAAA"), J));
        Assert.Equal(HttpStatusCode.NotFound, wrong.Code);
        Assert.Contains("No application matches that number and code.", wrong.Body);
        // Unknown number gives the same answer.
        Assert.Contains("No application matches", (await Fail(anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest("APP/2027/9999", ok.TrackingCode), J))).Body);
        for (var i = 1; i < AdmissionMath.MaxTrackingFailures; i++) await anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest(ok.ApplicationNumber, "AAAAA-AAAAA"), J);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest(ok.ApplicationNumber, ok.TrackingCode), J))).Code);

        // "Get a new code" with the wrong mobile: accepted, but nothing changes.
        var id = await AppIdAsync(ok.ApplicationNumber);
        var before = await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionApplications.Where(a => a.Id == id).Select(a => a.TrackingToken).FirstAsync());
        Assert.Equal(HttpStatusCode.Accepted, (await anon.PostAsJsonAsync($"{Portal}/resend-code", new ResendCodeRequest(ok.ApplicationNumber, "9999999999"), J)).StatusCode);
        Assert.Equal(before, await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionApplications.Where(a => a.Id == id).Select(a => a.TrackingToken).FirstAsync()));
        // With the registered mobile: a new code, lock cleared; the old code stops working.
        Assert.Equal(HttpStatusCode.Accepted, (await anon.PostAsJsonAsync($"{Portal}/resend-code", new ResendCodeRequest(ok.ApplicationNumber, "+91 98123 00011"), J)).StatusCode);
        var after = await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionApplications.Where(a => a.Id == id).Select(a => new { a.TrackingToken, a.TrackingFailures }).FirstAsync());
        Assert.NotEqual(before, after.TrackingToken);
        Assert.Equal(0, after.TrackingFailures);
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(anon.PostAsJsonAsync($"{Portal}/track", new TrackRequest(ok.ApplicationNumber, ok.TrackingCode), J))).Code);
    }

    [Fact]
    public async Task Documents_and_online_fee_through_the_hosted_checkout()
    {
        var anon = api.CreateClient();
        var ok = await ApplyAsync("UKG", "Payal", 5, "9812300021");
        var track = new TrackRequest(ok.ApplicationNumber, ok.TrackingCode);

        // Upload: PDF accepted, a text file refused, unknown types refused.
        async Task<HttpResponseMessage> Upload(string type, byte[] bytes, string name)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent(ok.ApplicationNumber), "applicationNumber" }, { new StringContent(ok.TrackingCode), "code" }, { new StringContent(type), "documentType" },
                { new ByteArrayContent(bytes), "file", name }
            };
            return await anon.PostAsync($"{Portal}/track/documents", form);
        }
        var pdf = AdmissionDemoSeeder.Pdf("Birth certificate - Payal");
        var up = await Ok<TrackedApplication>(Upload("birth_certificate", pdf, "bc.pdf"));
        Assert.True(up.Needs.Single(n => n.Code == "birth_certificate").Uploaded);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload("photo", "hello"u8.ToArray(), "photo.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload("passport", pdf, "p.pdf")).StatusCode);
        // Replacing keeps one file per type.
        await Ok<TrackedApplication>(Upload("birth_certificate", pdf, "bc-2.pdf"));
        var id = await AppIdAsync(ok.ApplicationNumber);
        Assert.Equal(1, await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionDocuments.CountAsync(d => d.AdmissionApplicationId == id && d.DocumentType == "birth_certificate")));

        // Admission files: the desk can open them, a teacher can't.
        var fileId = await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionDocuments.Where(d => d.AdmissionApplicationId == id).Select(d => d.FileAttachmentId).FirstAsync());
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/files/{fileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await teacher.GetAsync($"/api/v1/files/{fileId}")).StatusCode);

        // Online fee: hosted page, simulator, verify.
        var start = await Ok<FeeCheckoutStart>(anon.PostAsJsonAsync($"{Portal}/track/pay", track, J));
        Assert.Equal(500, start.Amount);
        var token = Regex.Match(start.CheckoutUrl, "/apply-pay/([^/?]+)$").Groups[1].Value;
        var page = await anon.GetStringAsync($"/apply-pay/{token}");
        Assert.Contains("Application fee", page);
        Assert.Contains("Payal Tester", page);
        Assert.Contains("'/apply-pay/'", page.Replace("\"/apply-pay/\"", "'/apply-pay/'"));
        var sim = await (await anon.PostAsync($"/apply-pay/{token}/simulate?success=true", null)).Content.ReadFromJsonAsync<Dictionary<string, string>>(J);
        var paymentId = await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionFeePayments.Where(p => p.AdmissionApplicationId == id).Select(p => p.Id).FirstAsync());
        var result = await Ok<TransactionResult>(anon.PostAsJsonAsync($"/apply-pay/{token}/verify", new VerifyRequest(paymentId, sim!["paymentId"], sim["orderId"], sim["signature"]), J));
        Assert.Equal(PaymentStatus.Success, result.Status);
        Assert.StartsWith("AF-APP-2027-", result.ReceiptNumber);
        // The webhook that follows finds it settled; nothing is recorded twice.
        await Task.Delay(1200);
        Assert.Equal(1, await InSchoolAsync(s => s.Get<AppDbContext>().AdmissionFeePayments.CountAsync(p => p.AdmissionApplicationId == id && p.Status == PaymentStatus.Success)));

        var paid = await Ok<TrackedApplication>(anon.PostAsJsonAsync($"{Portal}/track", track, J));
        Assert.True(paid.FeePaid);
        Assert.Equal(result.ReceiptNumber, paid.FeeReceiptNumber);
        Assert.False(paid.CanPayOnline);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(anon.PostAsJsonAsync($"{Portal}/track/pay", track, J))).Code);
        Assert.True(await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.AnyAsync(n => n.Type == "ADMISSION_FEE_PAID")));

        var detail = await Ok<ApplicationDetail>(admin.GetAsync($"/api/v1/admissions/applications/{id}"));
        Assert.True(detail.FeePaid);
        Assert.Single(detail.Payments, p => p.Status == PaymentStatus.Success && p.Method == AdmissionFeeMethod.Online);
        // Bad tokens.
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/apply-pay/not-a-token")).StatusCode);
    }

    [Fact]
    public async Task Office_decisions_fee_seats_and_waitlist()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/admissions/applications")).StatusCode);

        var ok = await ApplyAsync("Class 9", "Deepa", 14, "9812300031");
        var id = await AppIdAsync(ok.ApplicationNumber);
        string U(string tail = "") => $"/api/v1/admissions/applications/{id}{tail}";

        // Approval waits for the fee.
        var noFee = await Fail(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("approve", null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noFee.Code);
        Assert.Contains("fee", noFee.Body);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PostAsJsonAsync(U("/fee"), new CounterFeeRequest(500, "barter", null), J))).Code);
        var withFee = await Ok<ApplicationDetail>(admin.PostAsJsonAsync(U("/fee"), new CounterFeeRequest(500, "upi", "UPI99887"), J));
        Assert.True(withFee.FeePaid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync(U("/fee"), new CounterFeeRequest(500, "cash", null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PutAsJsonAsync(U("/fee-waiver"), new WaiveFeeRequest(true, null), J))).Code);

        // Interview, then a reason is required to reject.
        var at = DateTime.UtcNow.AddDays(3);
        var iv = await Ok<ApplicationDetail>(admin.PutAsJsonAsync(U("/interview"), new InterviewRequest(at, "Room 9A"), J));
        Assert.Equal(AdmissionStatus.UnderReview, iv.Status);
        Assert.Contains(iv.Activity, a => a.Kind == "interview" && a.Visible);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("reject", null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("reopen", null), J))).Code);

        // Class 9 has 4 seats: fill them, then the next approval is refused and waitlisted instead.
        var approved = await Ok<ApplicationDetail>(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("approve", "Welcome!"), J));
        Assert.Equal(AdmissionStatus.Approved, approved.Status);
        Assert.Equal(["enrol", "waitlist", "reject", "withdraw"], approved.Actions);
        var others = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            var o = await ApplyAsync("Class 9", $"Seat{(char)('A' + i)}", 14, $"98123001{40 + i}");
            var oid = await AppIdAsync(o.ApplicationNumber);
            await Ok<ApplicationDetail>(admin.PutAsJsonAsync($"/api/v1/admissions/applications/{oid}/fee-waiver", new WaiveFeeRequest(true, "Staff ward"), J));
            others.Add(oid);
        }
        var seats = approved.Seats;
        var free = seats.Left!.Value;
        for (var i = 0; i < free; i++) await Ok<ApplicationDetail>(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{others[i]}/decision", new DecisionRequest("approve", null), J));
        var full = await Fail(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{others[free]}/decision", new DecisionRequest("approve", null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, full.Code);
        Assert.Contains("No seats are left", full.Body);
        var w1 = await Ok<ApplicationDetail>(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{others[free]}/decision", new DecisionRequest("waitlist", null), J));
        var w2 = await Ok<ApplicationDetail>(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{others[free + 1]}/decision", new DecisionRequest("waitlist", null), J));
        Assert.Equal(1, w1.WaitlistPosition);
        Assert.Equal(2, w2.WaitlistPosition);

        // Reorder the waitlist.
        var reordered = await Ok<List<ApplicationListItem>>(admin.PutAsJsonAsync("/api/v1/admissions/waitlist", new WaitlistOrderRequest(w1.ClassId, [w2.Id, w1.Id]), J));
        Assert.Equal([w2.Id, w1.Id], reordered.Select(r => r.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PutAsJsonAsync("/api/v1/admissions/waitlist", new WaitlistOrderRequest(w1.ClassId, [w2.Id]), J))).Code);

        // The family of an offer withdraws: the seat is free and the desk is told who is next.
        var withdrawn = await Ok<ApplicationDetail>(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("withdraw", "Family moved to Delhi."), J));
        Assert.Equal(AdmissionStatus.Withdrawn, withdrawn.Status);
        Assert.True(await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.AnyAsync(n => n.Type == "ADMISSION_SEAT_FREE" && n.Body.Contains("Seat") )));
        // Offer from the waitlist: positions renumber.
        await Ok<ApplicationDetail>(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{w2.Id}/decision", new DecisionRequest("approve", null), J));
        Assert.Equal(1, (await Ok<ApplicationDetail>(admin.GetAsync($"/api/v1/admissions/applications/{w1.Id}"))).WaitlistPosition);
        // Reopen the withdrawn one.
        Assert.Equal(AdmissionStatus.UnderReview, (await Ok<ApplicationDetail>(admin.PostAsJsonAsync(U("/decision"), new DecisionRequest("reopen", null), J))).Status);

        // Lists, filters and the summary agree.
        var waitlisted = await Ok<PagedResult<ApplicationListItem>>(admin.GetAsync($"/api/v1/admissions/applications?status=Waitlisted&classId={w1.ClassId}"));
        Assert.Equal([w1.Id], waitlisted.Items.Select(x => x.Id));
        var search = await Ok<PagedResult<ApplicationListItem>>(admin.GetAsync("/api/v1/admissions/applications?search=deepa"));
        Assert.Single(search.Items);
        var summary = await Ok<AdmissionSummary>(admin.GetAsync("/api/v1/admissions/summary"));
        var c9 = summary.Classes.Single(c => c.ClassName == "Class 9");
        Assert.Equal(0, c9.SeatsLeft);
        Assert.Equal(1, c9.Waitlisted);
        var xlsx = await admin.GetAsync("/api/v1/admissions/applications/export?status=Approved");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Enrolment_creates_the_student_with_parents_documents_and_fees()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        // Kabir (Nursery) is approved in the demo data with documents and the fee paid online.
        var kabir = await AppIdAsync("APP/2027/0003");
        var detail = await Ok<ApplicationDetail>(admin.GetAsync($"/api/v1/admissions/applications/{kabir}"));
        Assert.Equal(AdmissionStatus.Approved, detail.Status);
        var sections = await Ok<List<SectionChoice>>(admin.GetAsync($"/api/v1/admissions/applications/{kabir}/sections"));
        var a = sections.Single(s => s.Name == "A");

        // The accountant can't enrol (no admissions permission); a section of another class is refused.
        var accounts = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await accounts.PostAsJsonAsync($"/api/v1/admissions/applications/{kabir}/enrol", new EnrolRequest(a.Id, new DateOnly(2027, 4, 1), null, null, null, null), J)).StatusCode);
        var otherSection = await InSchoolAsync(s => s.Get<AppDbContext>().Sections.Where(x => x.Class.Name == "Class 6" && x.AcademicSession.Name == "2027-28").Select(x => x.Id).FirstAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{kabir}/enrol", new EnrolRequest(otherSection, new DateOnly(2027, 4, 1), null, null, null, null), J))).Code);

        // Give 2027-28 Nursery this year's fee structure so the new student gets dues.
        var nextSession = await InSchoolAsync(s => s.Get<AppDbContext>().AcademicSessions.Where(x => x.Name == "2027-28").Select(x => x.Id).FirstAsync());
        var nurseryNow = (await Ok<List<SchoolERP.Application.Fees.StructureListItem>>(admin.GetAsync("/api/v1/fees/structures"))).First(x => x.ClassName == "Nursery" && x.IsActive);
        await Ok<SchoolERP.Application.Fees.CopyResult>(admin.PostAsJsonAsync($"/api/v1/fees/structures/{nurseryNow.Id}/copy", new SchoolERP.Application.Fees.CopyStructureRequest([nurseryNow.ClassId], nextSession), J));
        var nurseryNext = (await Ok<List<SchoolERP.Application.Fees.StructureListItem>>(admin.GetAsync($"/api/v1/fees/structures?sessionId={nextSession}"))).Single(x => x.ClassName == "Nursery");
        if (!nurseryNext.IsActive) await Ok<SchoolERP.Application.Fees.StructureDetail>(admin.PostAsync($"/api/v1/fees/structures/{nurseryNext.Id}/active?value=true", null));
        var r = await Ok<EnrolResult>(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{kabir}/enrol", new EnrolRequest(a.Id, new DateOnly(2027, 4, 1), 7, null, true, true), J));
        Assert.StartsWith("2027/", r.AdmissionNumber);
        Assert.Equal("Kabir Malhotra", r.StudentName);
        Assert.Equal("Nursery A", r.Section);
        Assert.Equal(1, r.ParentsCreated);   // the mother has no mobile on the form
        Assert.Contains(r.Notes, n => n.Contains("not added as a parent"));
        Assert.True(r.DocumentsCopied >= 2);
        Assert.Equal(nurseryNext.Name, r.FeeStructure);
        Assert.True(await InSchoolAsync(s => s.Get<AppDbContext>().FeeDemands.AnyAsync(d => d.StudentId == r.StudentId && d.AcademicSessionId == nextSession)));

        var student = await Ok<SchoolERP.Application.People.StudentDetail>(admin.GetAsync($"/api/v1/students/{r.StudentId}"));
        Assert.Equal(7, student.Current!.RollNumber);
        Assert.Equal("2027-28", student.Current.SessionName);
        Assert.Contains(student.Parents, p => p.Relationship == "Father" && p.Mobile.EndsWith("9876501003"));
        Assert.Equal(r.DocumentsCopied, student.Documents.Count);
        Assert.Contains(student.Documents, d => d.DocumentType == "Birth certificate" && d.IsVerified);
        // The copied document opens under the student's own access rules.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/files/{student.Documents[0].FileId}")).StatusCode);

        var after = await Ok<ApplicationDetail>(admin.GetAsync($"/api/v1/admissions/applications/{kabir}"));
        Assert.Equal(AdmissionStatus.Enrolled, after.Status);
        Assert.Equal(r.AdmissionNumber, after.AdmissionNumber);
        Assert.Empty(after.Actions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{kabir}/enrol", new EnrolRequest(a.Id, new DateOnly(2027, 4, 1), null, null, null, null), J))).Code);
        // The family sees the admission number.
        var tracked = await InSchoolAsync(async s =>
        {
            var app = await s.Get<AppDbContext>().AdmissionApplications.FirstAsync(x => x.Id == kabir);
            return await s.Get<PublicAdmissionService>().ViewAsync(app, CancellationToken.None);
        });
        Assert.Equal(r.AdmissionNumber, tracked.AdmissionNumber);
        Assert.False(tracked.CanUpload);

        // Not approved yet: can't enrol.
        var myra = await AppIdAsync("APP/2027/0004");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/admissions/applications/{myra}/enrol", new EnrolRequest(a.Id, new DateOnly(2027, 4, 1), null, null, null, null), J))).Code);
    }

    [Fact]
    public async Task Enquiries_follow_up_and_conversion()
    {
        var anon = api.CreateClient();
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var info = await InfoAsync();
        var res = await anon.PostAsJsonAsync($"{Portal}/enquiries", new PublicEnquiryRequest("Gauri", "Sunita Devi", "98123 00051", null, info.Classes.Single(c => c.Name == "Class 6").ClassId, "Is there a bus from Kharar?", null), J);
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync($"{Portal}/enquiries", new PublicEnquiryRequest("X", "Y", "123", null, null, null, null), J)).StatusCode);

        var list = await Ok<PagedResult<EnquiryView>>(admin.GetAsync("/api/v1/admissions/enquiries?search=gauri"));
        var e = Assert.Single(list.Items);
        Assert.Equal("website", e.Source);
        Assert.Equal("Class 6", e.ClassSought);
        Assert.Equal("9812300051", e.Mobile);
        Assert.True(await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.AnyAsync(n => n.Type == "ADMISSION_ENQUIRY" && n.Body.Contains("Gauri"))));

        var due = await Ok<PagedResult<EnquiryView>>(admin.GetAsync("/api/v1/admissions/enquiries?dueOnly=true&pageSize=100"));
        Assert.Contains(due.Items, x => x.Id == e.Id);
        var next = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
        var called = await Ok<EnquiryView>(admin.PostAsJsonAsync($"/api/v1/admissions/enquiries/{e.Id}/follow-up", new FollowUpRequest("Contacted", "Shared bus route 3 details.", next, null), J));
        Assert.Equal("Contacted", called.Status);
        Assert.Contains("Shared bus route 3 details.", called.Notes);
        Assert.Equal(next, called.NextFollowUpOn);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PostAsJsonAsync($"/api/v1/admissions/enquiries/{e.Id}/follow-up", new FollowUpRequest("Closed", null, null, null), J))).Code);

        // Walk-in conversion: an application from the enquiry, fee waived.
        var app = await Ok<ApplicationDetail>(admin.PostAsJsonAsync("/api/v1/admissions/applications",
            new OfficeApplicationRequest(e.ClassId!.Value, Form("Gauri", "Devi", info.AgeAsOn.AddYears(-11).AddDays(-20), "9812300051"), e.Id, true), J));
        Assert.Equal("office", app.Source);
        Assert.True(app.FeeWaived);
        Assert.Equal(e.Id, app.EnquiryId);
        var converted = await Ok<EnquiryView>(admin.GetAsync($"/api/v1/admissions/enquiries/{e.Id}"));
        Assert.Equal("Converted", converted.Status);
        Assert.Equal(app.ApplicationNumber, converted.ApplicationNumber);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.DeleteAsync($"/api/v1/admissions/enquiries/{e.Id}"))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync("/api/v1/admissions/applications",
            new OfficeApplicationRequest(e.ClassId!.Value, Form("Gauri2", "Devi", info.AgeAsOn.AddYears(-11), "9812300052"), e.Id, false), J))).Code);

        // The office can edit the form; the change is on the timeline.
        var edited = await Ok<ApplicationDetail>(admin.PutAsJsonAsync($"/api/v1/admissions/applications/{app.Id}",
            new UpdateApplicationRequest(app.ClassId, app.Form with { FirstName = "Gauri", LastName = "Sharma" }), J));
        Assert.Equal("Gauri Sharma", AdmissionCoreService.NameOf(edited.Form));
        Assert.Contains(edited.Activity, x => x.Kind == "edit" && x.Text.Contains("Gauri Devi → Gauri Sharma"));
        var xlsx = await admin.GetAsync("/api/v1/admissions/enquiries/export");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
    }

    [Fact]
    public async Task Settings_round_trip_and_closing_the_portal()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var s = await Ok<AdmissionSettings>(admin.GetAsync("/api/v1/admissions/settings"));
        Assert.True(s.PortalOpen);
        Assert.Equal(7, s.Classes.Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PutAsJsonAsync("/api/v1/admissions/settings", s with { NumberPrefix = "A B" }, J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PutAsJsonAsync("/api/v1/admissions/settings", s with { Classes = [new(Guid.NewGuid(), true, null, null, null)] }, J))).Code);
        try
        {
            await Ok<AdmissionSettings>(admin.PutAsJsonAsync("/api/v1/admissions/settings", s with { PortalOpen = false }, J));
            var info = await InfoAsync();
            Assert.False(info.Open);
            Assert.NotNull(info.ClosedReason);
            var class1 = info.Classes.Single(c => c.Name == "Class 1").ClassId;
            var closed = await Fail(api.CreateClient().PostAsJsonAsync($"{Portal}/applications", new PublicApplicationRequest(class1, Form("Late", "Rao", info.AgeAsOn.AddYears(-6).AddDays(-30), "9812300061"), true, null), J));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, closed.Code);
            Assert.Contains("not open", closed.Body);
            // Walk-ins still work at the desk while the portal is closed (and the age rule doesn't block them).
            await Ok<ApplicationDetail>(admin.PostAsJsonAsync("/api/v1/admissions/applications", new OfficeApplicationRequest(class1, Form("Late", "Rao", info.AgeAsOn.AddYears(-5), "9812300061"), null, false), J));
        }
        finally { await admin.PutAsJsonAsync("/api/v1/admissions/settings", s, J); }
    }
}
