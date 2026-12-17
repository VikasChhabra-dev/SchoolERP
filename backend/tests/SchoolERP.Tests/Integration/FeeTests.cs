using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payroll;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 9. Demo seed: structures for every class (quarterly installments, per-day late fee ₹10 after 10 days, max ₹500),
/// dues generated, quarterly collections through the counter, payroll finalized April–November. Each test admits its own
/// students into Class 1 (no seeded students) so the checks don't depend on seeded payments.
/// </summary>
public class FeeTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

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
        var ctx = scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>();
        ctx.RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var school = await db.Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        using var s2 = api.Services.CreateScope();
        s2.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem(school);
        return await work(s2.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static int _seq;

    /// <summary>Admits a new Class 1 A student (with a parent mapping to nobody) and generates their dues from the Class 1 structure.</summary>
    private async Task<Guid> NewStudentAsync(HttpClient accountant)
    {
        var id = await InSchoolAsync(async db =>
        {
            var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent);
            var section = await db.Sections.FirstAsync(s => s.Class.Name == "Class 1" && s.Name == "A" && s.AcademicSessionId == session.Id);
            var n = Interlocked.Increment(ref _seq);
            var st = new Student { AdmissionNumber = $"T9/{Guid.NewGuid():N}"[..12], AdmissionDate = session.StartDate, FirstName = $"Fee{n}", LastName = "Test",
                DateOfBirth = new(2019, 5, 5), Gender = Gender.Female };
            db.Students.Add(st);
            db.StudentEnrollments.Add(new StudentEnrollment { StudentId = st.Id, AcademicSessionId = session.Id, SectionId = section.Id, RollNumber = 100 + n, EnrolledOn = session.StartDate });
            await db.SaveChangesAsync();
            return st.Id;
        });
        var structure = (await accountant.GetFromJsonAsync<List<StructureListItem>>("/api/v1/fees/structures", J))!.Single(s => s.ClassName == "Class 1");
        await Ok<GenerateResult>(accountant.PostAsync($"/api/v1/fees/structures/{structure.Id}/generate", null));
        return id;
    }

    /// <summary>The ledger is the source of truth: its balance must equal the open dues for the student.</summary>
    private Task AssertLedgerBalancedAsync(Guid studentId) => InSchoolAsync(async db =>
    {
        var ledger = await db.StudentFeeLedgers.Where(l => l.StudentId == studentId).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
        var open = await db.FeeDemands.Where(d => d.StudentId == studentId && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid))
            .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount)) ?? 0;
        Assert.Equal(open, ledger);
        return true;
    });

    private async Task<HttpClient> CashierWithShiftAsync()
    {
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        var res = await cashier.GetAsync("/api/v1/fees/shifts/current");
        var body = await res.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body) || body == "null" || body.Contains("\"closedAt\":\"")) await Ok<ShiftView>(cashier.PostAsJsonAsync("/api/v1/fees/shifts", new OpenShiftRequest(1000), J));
        return cashier;
    }

    private static CollectRequest Pay(decimal amount, PaymentMode mode = PaymentMode.Cash, IReadOnlyList<Guid>? demands = null) =>
        new(amount, mode, mode == PaymentMode.Cash ? null : "123456", mode == PaymentMode.Cheque ? "SBI" : null, demands, null, Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Setup_rules_and_permissions()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        var heads = (await acc.GetFromJsonAsync<List<FeeHeadView>>("/api/v1/fees/heads", J))!;
        var tuition = heads.Single(h => h.Code == "TUITION");
        Assert.True(tuition.InUse);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.DeleteAsync($"/api/v1/fees/heads/{tuition.Id}")));
        Assert.Equal(HttpStatusCode.Conflict, await Status(acc.PostAsJsonAsync("/api/v1/fees/heads", new SaveFeeHeadRequest("TUITION", "Dup", false, false, 1), J)));
        Assert.Equal(HttpStatusCode.Conflict, await Status(acc.PostAsJsonAsync("/api/v1/fees/heads", new SaveFeeHeadRequest("PREV_DUES", "Mine", false, false, 1), J)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(cashier.PostAsJsonAsync("/api/v1/fees/heads", new SaveFeeHeadRequest("XYZ", "Xyz", false, false, 1), J)));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(acc.PostAsJsonAsync("/api/v1/fees/late-fee-rules", new SaveLateFeeRuleRequest("Bad", LateFeeType.PerDay, 5, 0, null, true), J)));

        var classes = (await acc.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!;
        var list = (await acc.GetFromJsonAsync<List<StructureListItem>>("/api/v1/fees/structures", J))!;
        Assert.Equal(classes.Count, list.Count);
        var six = list.Single(s => s.ClassName == "Class 6");
        Assert.Equal(34, six.Students);
        var detail = await Ok<StructureDetail>(acc.GetAsync($"/api/v1/fees/structures/{six.Id}"));
        Assert.Equal(4, detail.Installments.Count);
        Assert.Equal(detail.AnnualTotal, detail.Installments.Sum(i => i.Amount));
        var items = detail.Items.Select(i => new StructureItemDto(i.HeadId, i.Amount, i.Frequency)).ToList();
        var inst = detail.Installments.Select(i => new InstallmentDto(i.Id, i.Name, i.DueDate, i.GracePeriodDays, i.SharePercent, i.LateFeeRuleId)).ToList();
        var req = new SaveStructureRequest(detail.AcademicSessionId, detail.ClassId, null, "Dup", items, inst.Select(i => i with { Id = null }).ToList());
        Assert.Equal(HttpStatusCode.Conflict, await Status(acc.PostAsJsonAsync("/api/v1/fees/structures", req, J)));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(acc.PutAsJsonAsync($"/api/v1/fees/structures/{six.Id}", req with { Installments = inst.Select(i => i with { SharePercent = 20 }).ToList() }, J)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PutAsJsonAsync($"/api/v1/fees/structures/{six.Id}",
            req with { Installments = inst.Select((i, k) => k == 3 ? i with { DueDate = new(2027, 5, 1) } : i).ToList() }, J)));     // outside the session
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PutAsJsonAsync($"/api/v1/fees/structures/{six.Id}", req with { Installments = inst.Take(3).Select(i => i with { SharePercent = i == inst[0] ? 50 : 25 }).ToList() }, J)));   // removing an installment with dues
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.DeleteAsync($"/api/v1/fees/structures/{six.Id}")));
    }

    [Fact]
    public async Task Generating_dues_is_repeatable_and_follows_structure_changes()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var sid = await NewStudentAsync(acc);
        var account = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        var structure = await Ok<StructureDetail>(acc.GetAsync($"/api/v1/fees/structures/{account.StructureId}"));
        Assert.Equal(structure.AnnualTotal, account.Demands.Sum(d => d.Gross));
        Assert.Contains(account.OptionalHeads, h => h.HeadName == "Transport fee" && !h.OptedIn);
        Assert.All(account.Demands.GroupBy(d => d.InstallmentId), g => Assert.Single(g.Select(d => d.DueDate).Distinct()));

        var again = await Ok<GenerateResult>(acc.PostAsync($"/api/v1/fees/structures/{structure.Id}/generate", null));
        Assert.Equal(0, again.Created);

        // Transport opted in → four more dues; the tuition rises → unpaid dues revised.
        var transport = account.OptionalHeads.Single(h => h.HeadName == "Transport fee");
        account = await Ok<StudentFeeAccount>(acc.PutAsJsonAsync($"/api/v1/fees/students/{sid}/optional-heads", new SetOptionalHeadsRequest(account.AcademicSessionId!.Value, [transport.HeadId]), J));
        Assert.Equal(4, account.Demands.Count(d => d.HeadName == "Transport fee"));
        var items = structure.Items.Select(i => new StructureItemDto(i.HeadId, i.HeadName == "Tuition fee" ? i.Amount + 100 : i.Amount, i.Frequency)).ToList();
        await Ok<StructureDetail>(acc.PutAsJsonAsync($"/api/v1/fees/structures/{structure.Id}", new SaveStructureRequest(structure.AcademicSessionId, structure.ClassId, null, structure.Name, items,
            structure.Installments.Select(i => new InstallmentDto(i.Id, i.Name, i.DueDate, i.GracePeriodDays, i.SharePercent, i.LateFeeRuleId)).ToList()), J));
        var regen = await Ok<GenerateResult>(acc.PostAsync($"/api/v1/fees/structures/{structure.Id}/generate", null));
        Assert.True(regen.Updated > 0);
        account = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.Equal(structure.Items.Single(i => i.HeadName == "Tuition fee").AnnualAmount + 1200, account.Demands.Where(d => d.HeadName == "Tuition fee").Sum(d => d.Gross));
        await AssertLedgerBalancedAsync(sid);

        // Put the structure back for the other tests.
        await Ok<StructureDetail>(acc.PutAsJsonAsync($"/api/v1/fees/structures/{structure.Id}", new SaveStructureRequest(structure.AcademicSessionId, structure.ClassId, null, structure.Name,
            structure.Items.Select(i => new StructureItemDto(i.HeadId, i.Amount, i.Frequency)).ToList(),
            structure.Installments.Select(i => new InstallmentDto(i.Id, i.Name, i.DueDate, i.GracePeriodDays, i.SharePercent, i.LateFeeRuleId)).ToList()), J));
        await Ok<GenerateResult>(acc.PostAsync($"/api/v1/fees/structures/{structure.Id}/generate", null));
        await AssertLedgerBalancedAsync(sid);
    }

    [Fact]
    public async Task Late_fee_is_charged_once_per_installment_and_exemption_removes_it()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var cashier = await CashierWithShiftAsync();
        var sid = await NewStudentAsync(acc);
        var account = await Ok<StudentFeeAccount>(cashier.PostAsync($"/api/v1/fees/students/{sid}/late-fees/refresh", null));
        // Quarters 1–3 are long overdue (per-day ₹10 after 10 days, max ₹500 each); quarter 4 isn't due yet.
        var overdueInstallments = account.Demands.Where(d => d.IsOverdue).Select(d => d.InstallmentId).Distinct().Count();
        Assert.Equal(3, overdueInstallments);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
        static decimal Expected(DateOnly due, DateOnly today) => Math.Clamp((today.DayNumber - due.AddDays(10).DayNumber) * 10, 0, 500);
        Assert.Equal(Expected(new(2026, 4, 10), today) + Expected(new(2026, 7, 10), today) + Expected(new(2026, 10, 10), today), account.Summary.LateFee);
        Assert.Equal(3, account.Demands.Count(d => d.LateFee > 0));
        account = await Ok<StudentFeeAccount>(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/late-fee-exemption", new ReasonRequest("Medical emergency in the family"), J));
        Assert.Equal(0, account.Summary.LateFee);
        Assert.True(account.LateFeeExempt);
        await AssertLedgerBalancedAsync(sid);
    }

    [Fact]
    public async Task Counter_collection_allocates_oldest_first_with_gap_free_receipts_and_idempotency()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var cashier = await CashierWithShiftAsync();
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var sid = await NewStudentAsync(acc);
        var before = await Ok<StudentFeeAccount>(cashier.PostAsync($"/api/v1/fees/students/{sid}/late-fees/refresh", null));
        var q1 = before.Demands.Where(d => d.DueDate == before.Demands.Min(x => x.DueDate)).ToList();

        Assert.Equal(HttpStatusCode.Forbidden, await Status(parent.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(100), J)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(100), J)));   // accountant has no counter open
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(before.Summary.Outstanding + 1), J)));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(500, PaymentMode.Razorpay), J)));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", new CollectRequest(500, PaymentMode.Cheque, null, null, null, null, "x1"), J)));

        var pay = Pay(q1.Sum(d => d.Outstanding) + 1000, PaymentMode.Upi);
        var r1 = await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", pay, J));
        var dup = await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", pay, J));     // double click
        Assert.Equal(r1.Id, dup.Id);
        Assert.Equal(pay.Amount, r1.Snapshot.Amount);
        Assert.Equal(pay.Amount, r1.Snapshot.Lines.Sum(l => l.Amount));
        Assert.All(q1, d => Assert.Contains(r1.Snapshot.Lines, l => l.Description == d.Description));
        Assert.Equal(before.Summary.Outstanding - pay.Amount, r1.Snapshot.BalanceAfter);
        Assert.Contains("Rupees Only", r1.Snapshot.AmountInWords);

        var r2 = await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(200), J));
        static long N(string n) => long.Parse(n[(n.LastIndexOf('/') + 1)..]);
        Assert.Equal(N(r1.Snapshot.ReceiptNumber) + 1, N(r2.Snapshot.ReceiptNumber));

        var after = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.All(after.Demands.Where(d => q1.Any(x => x.Id == d.Id)), d => Assert.Equal(DemandStatus.Paid, d.Status));
        Assert.Equal(2, after.Payments.Count);
        await AssertLedgerBalancedAsync(sid);

        // PDF, and a counter reprint is counted as a duplicate.
        var pdf = await cashier.GetAsync($"/api/v1/fees/receipts/{r1.Id}/pdf?duplicate=true");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, (await Ok<ReceiptView>(cashier.GetAsync($"/api/v1/fees/receipts/{r1.Id}"))).DuplicatePrintCount);
        Assert.Equal(HttpStatusCode.Forbidden, await Status(parent.GetAsync($"/api/v1/fees/receipts/{r1.Id}")));       // not their child
    }

    [Fact]
    public async Task Cancelling_a_receipt_reverses_it_and_amounts_stay_immutable()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var cashier = await CashierWithShiftAsync();
        var sid = await NewStudentAsync(acc);
        var before = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        var r = await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(3000, PaymentMode.Cheque), J));

        Assert.Equal(HttpStatusCode.Forbidden, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/receipts/{r.Id}/cancel", new ReasonRequest("x"), J)));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(acc.PostAsJsonAsync($"/api/v1/fees/receipts/{r.Id}/cancel", new ReasonRequest(""), J)));
        var cancelled = await Ok<ReceiptView>(acc.PostAsJsonAsync($"/api/v1/fees/receipts/{r.Id}/cancel", new ReasonRequest("Cheque bounced"), J));
        Assert.True(cancelled.IsCancelled);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/receipts/{r.Id}/cancel", new ReasonRequest("again"), J)));
        var after = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.Equal(before.Summary.Paid, after.Summary.Paid);
        Assert.Contains(after.Payments, p => p.IsReversal && p.Amount == -3000);
        await AssertLedgerBalancedAsync(sid);

        await InSchoolAsync(async db =>
        {
            Assert.True(await db.FeeAuditLogs.AnyAsync(a => a.Action == "RECEIPT_CANCELLED" && a.EntityId == r.Id));
            var p = await db.FeePayments.FirstAsync(x => x.Id == r.PaymentId);
            p.Amount = 1;
            await Assert.ThrowsAsync<DomainRuleViolationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.FeePayments.Remove(await db.FeePayments.FirstAsync(x => x.Id == r.PaymentId));
            await Assert.ThrowsAsync<DomainRuleViolationException>(() => db.SaveChangesAsync());
            return true;
        });
    }

    [Fact]
    public async Task Concessions_charges_and_waivers()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        var sid = await NewStudentAsync(acc);
        var heads = (await acc.GetFromJsonAsync<List<FeeHeadView>>("/api/v1/fees/heads", J))!;
        var tuition = heads.Single(h => h.Code == "TUITION");

        Assert.Equal(HttpStatusCode.Forbidden, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/concessions",
            new AddConcessionRequest(null, ConcessionKind.Scholarship, DiscountType.Percentage, 10, tuition.Id, "x"), J)));
        var a = await Ok<StudentFeeAccount>(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/concessions",
            new AddConcessionRequest(null, ConcessionKind.Scholarship, DiscountType.Percentage, 10, tuition.Id, "Sports quota"), J));
        var tuitionGross = a.Demands.Where(d => d.HeadId == tuition.Id).Sum(d => d.Gross);
        Assert.Equal(tuitionGross / 10, a.Summary.Discount);
        a = await Ok<StudentFeeAccount>(acc.PostAsJsonAsync($"/api/v1/fees/concessions/{a.Concessions.Single().Id}/withdraw", new ReasonRequest("Given by mistake"), J));
        Assert.Equal(0, a.Summary.Discount);
        Assert.False(a.Concessions.Single().IsActive);

        a = await Ok<StudentFeeAccount>(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/charges", new AddChargeRequest(heads.Single(h => h.Code == "ID_CARD").Id, 150, new(2026, 12, 1), "Lost ID card"), J));
        var charge = a.Demands.Single(d => d.Description.Contains("Lost ID card"));
        a = await Ok<StudentFeeAccount>(acc.PostAsJsonAsync($"/api/v1/fees/demands/{charge.Id}/waive", new WaiveRequest(null, "Principal's discretion"), J));
        Assert.Equal(DemandStatus.Waived, a.Demands.Single(d => d.Id == charge.Id).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/demands/{charge.Id}/waive", new WaiveRequest(null, "again"), J)));
        var q4 = a.Demands.Where(d => !d.IsOverdue && d.InstallmentId != null).First();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/demands/{q4.Id}/cancel", new ReasonRequest("no"), J)));
        await AssertLedgerBalancedAsync(sid);
    }

    [Fact]
    public async Task Refund_needs_a_second_person_and_completion_reopens_the_dues()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var principal = await api.ClientForAsync(Demo, "principal@demo-school.in");
        var cashier = await CashierWithShiftAsync();
        var sid = await NewStudentAsync(acc);
        var r = await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(4000), J));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync("/api/v1/fees/refunds", new RequestRefundRequest(r.PaymentId, 4001, RefundReason.Duplicate, "Paid twice", false), J)));
        var req = await Ok<RefundView>(acc.PostAsJsonAsync("/api/v1/fees/refunds", new RequestRefundRequest(r.PaymentId, 1500, RefundReason.Duplicate, "Paid twice by mistake", false), J));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(acc.PostAsync($"/api/v1/fees/refunds/{req.Id}/approve", null)));     // requester can't approve
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(cashier.PostAsJsonAsync($"/api/v1/fees/refunds/{req.Id}/complete", new CompleteRefundRequest(PaymentMode.Cash, null), J)));
        await Ok<RefundView>(principal.PostAsync($"/api/v1/fees/refunds/{req.Id}/approve", null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/receipts/{r.Id}/cancel", new ReasonRequest("x"), J)));   // refund exists
        var done = await Ok<RefundView>(cashier.PostAsJsonAsync($"/api/v1/fees/refunds/{req.Id}/complete", new CompleteRefundRequest(PaymentMode.Cash, null), J));
        Assert.Equal(RefundStatus.Completed, done.Status);
        var a = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.Equal(2500, a.Summary.Paid);
        Assert.Equal(1500, a.Payments.Single(p => !p.IsReversal).Refunded);
        await AssertLedgerBalancedAsync(sid);
    }

    [Fact]
    public async Task Leaving_settlement_and_fee_clearance_for_a_tc()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var cashier = await CashierWithShiftAsync();
        var sid = await NewStudentAsync(acc);
        var leaving = new DateOnly(2026, 12, 20);

        var tc = await admin.PostAsJsonAsync($"/api/v1/students/{sid}/transfer", new { leavingDate = leaving, reason = "Moving city", transferredToSchool = "KV Pune", issueTransferCertificate = true }, J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tc.StatusCode);
        Assert.Contains("Fee dues", await tc.Content.ReadAsStringAsync());

        // Pay the dues up to the leaving date and the January quarter in advance; then settle.
        var preview = await Ok<SettlementPreview>(acc.GetAsync($"/api/v1/fees/students/{sid}/settlement?leavingDate={leaving:yyyy-MM-dd}"));
        Assert.True(preview.TcBlocked);
        Assert.NotEmpty(preview.FutureUnpaid);
        var all = (await Ok<StudentFeeAccount>(cashier.PostAsync($"/api/v1/fees/students/{sid}/late-fees/refresh", null))).Summary.Outstanding;
        await Ok<ReceiptView>(cashier.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(all), J));
        preview = await Ok<SettlementPreview>(acc.GetAsync($"/api/v1/fees/students/{sid}/settlement?leavingDate={leaving:yyyy-MM-dd}"));
        Assert.Equal(0, preview.DuesToCollect);
        Assert.Empty(preview.FutureUnpaid);
        Assert.True(preview.Refundable > 0);
        preview = await Ok<SettlementPreview>(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/settlement", new SettleRequest(leaving, false, true, "Relocating"), J));
        Assert.True(preview.AlreadySettled);
        var refunds = (await acc.GetFromJsonAsync<List<RefundView>>("/api/v1/fees/refunds?status=Requested", J))!.Where(r => r.StudentId == sid).ToList();
        Assert.NotEmpty(refunds);
        Assert.All(refunds, r => Assert.True(r.CancelDemands));

        var ok = await admin.PostAsJsonAsync($"/api/v1/students/{sid}/transfer", new { leavingDate = leaving, reason = "Moving city", transferredToSchool = "KV Pune", issueTransferCertificate = true }, J);
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());
        await AssertLedgerBalancedAsync(sid);
    }

    [Fact]
    public async Task Parents_see_their_childrens_fees_and_reports_are_for_the_office()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var children = (await parent.GetFromJsonAsync<List<Application.Mobile.ChildSummary>>("/api/v1/me/children", J))!;
        var aarav = children.Single(c => c.FullName.StartsWith("Aarav")).StudentId;

        var view = await Ok<StudentFeeAccount>(parent.GetAsync($"/api/v1/fees/students/{aarav}"));
        Assert.True(view.Summary.Overdue > 0);                       // seeded: quarter 3 only part-paid
        Assert.False(view.CanCollect);
        Assert.Empty(view.Refunds);
        Assert.Equal(view.Summary.Outstanding, view.Demands.Sum(d => d.Outstanding));
        Assert.NotEmpty(view.Payments);
        Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync($"/api/v1/fees/receipts/{view.Payments.First(p => p.ReceiptId != null).ReceiptId}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync($"/api/v1/fees/students/{aarav}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync($"/api/v1/fees/students/{aarav}")).StatusCode);
        foreach (var url in new[] { "/api/v1/fees/dashboard", "/api/v1/fees/reports/collection", "/api/v1/fees/reports/defaulters", "/api/v1/fees/receipts" })
            Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync(url)).StatusCode);

        var dash = await Ok<FeeDashboard>(acc.GetAsync("/api/v1/fees/dashboard"));
        Assert.True(dash.SessionCollected > 0 && dash.SessionOutstanding > 0);
        var defaulters = await Ok<List<DefaulterRow>>(acc.GetAsync("/api/v1/fees/reports/defaulters"));
        Assert.Contains(defaulters, d => d.StudentId == aarav);
        var collection = await Ok<CollectionReportDto>(acc.GetAsync("/api/v1/fees/reports/collection?from=2026-04-01&to=2026-12-31"));
        Assert.Equal(collection.Total, collection.Rows.Sum(r => r.Amount));
        Assert.Equal(collection.Total, collection.ByMode.Values.Sum());
        var summary = await Ok<FeeSummaryReport>(acc.GetAsync("/api/v1/fees/reports/summary"));
        Assert.Equal(summary.Total.Collected, summary.Classes.Sum(c => c.Collected));
        Assert.Contains(await Ok<List<ConcessionRow>>(acc.GetAsync("/api/v1/fees/reports/concessions")), c => c.Kind == ConcessionKind.Sibling);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            (await acc.GetAsync("/api/v1/fees/reports/defaulters/export")).Content.Headers.ContentType?.MediaType);

        var remind = await Ok<RemindResult>(acc.PostAsJsonAsync("/api/v1/fees/reports/defaulters/remind", new RemindRequest([aarav]), J));
        Assert.Equal(1, remind.Students);
        Assert.True(remind.Recipients >= 2);                        // the student and the demo parent
    }

    [Fact]
    public async Task Counter_shift_close_records_the_variance_and_needs_another_person_to_verify()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        await Ok<ShiftView>(acc.PostAsJsonAsync("/api/v1/fees/shifts", new OpenShiftRequest(500), J));
        Assert.Equal(HttpStatusCode.Conflict, await Status(acc.PostAsJsonAsync("/api/v1/fees/shifts", new OpenShiftRequest(500), J)));
        var sid = await NewStudentAsync(acc);
        await Ok<ReceiptView>(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(1200), J));
        var shift = (await Ok<ShiftView?>(acc.GetAsync("/api/v1/fees/shifts/current")))!;
        Assert.Equal(1700, shift.ExpectedCash);
        var closed = await Ok<ShiftView>(acc.PostAsJsonAsync($"/api/v1/fees/shifts/{shift.Id}/close", new CloseShiftRequest(1650), J));
        Assert.Equal(-50, closed.Variance);
        Assert.Equal(HttpStatusCode.Forbidden, await Status(acc.PostAsync($"/api/v1/fees/shifts/{shift.Id}/verify", null)));
        var principal = await api.ClientForAsync(Demo, "principal@demo-school.in");
        Assert.Equal("Demo Principal", (await Ok<ShiftView>(principal.PostAsync($"/api/v1/fees/shifts/{shift.Id}/verify", null))).VerifiedBy);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(acc.PostAsJsonAsync($"/api/v1/fees/students/{sid}/payments", Pay(100), J)));   // counter closed
    }

    [Fact]
    public async Task Carry_forward_moves_unpaid_dues_into_the_next_session()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var sid = await NewStudentAsync(acc);
        var before = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{sid}"));
        var (from, to) = await InSchoolAsync(async db =>
        {
            var cur = await db.AcademicSessions.FirstAsync(s => s.IsCurrent);
            var next = await db.AcademicSessions.FirstOrDefaultAsync(s => s.Name == "2027-28");
            if (next is null) { next = new AcademicSession { Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) }; db.AcademicSessions.Add(next); }
            var sec = new Section { ClassId = (await db.Classes.FirstAsync(c => c.Name == "Class 2")).Id, AcademicSessionId = next.Id, Name = $"T{Guid.NewGuid():N}"[..6], Capacity = 40 };
            db.Sections.Add(sec);
            db.StudentEnrollments.Add(new StudentEnrollment { StudentId = sid, AcademicSessionId = next.Id, SectionId = sec.Id, EnrolledOn = next.StartDate, IsCurrent = false });
            await db.SaveChangesAsync();
            return (cur.Id, next.Id);
        });
        var res = await Ok<CarryForwardResult>(acc.PostAsJsonAsync("/api/v1/fees/carry-forward", new CarryForwardRequest(from, to), J));
        Assert.True(res.Students >= 1);
        await InSchoolAsync(async db =>
        {
            var cf = await db.FeeDemands.SingleAsync(d => d.StudentId == sid && d.IsCarryForward);
            Assert.Equal(before.Summary.Outstanding, cf.GrossAmount);
            Assert.Equal(to, cf.AcademicSessionId);
            Assert.False(await db.FeeDemands.AnyAsync(d => d.StudentId == sid && d.AcademicSessionId == from && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid)));
            return true;
        });
        await AssertLedgerBalancedAsync(sid);
        await Ok<CarryForwardResult>(acc.PostAsJsonAsync("/api/v1/fees/carry-forward", new CarryForwardRequest(from, to), J));   // repeatable
        await InSchoolAsync(async db => { Assert.Equal(1, await db.FeeDemands.CountAsync(d => d.StudentId == sid && d.IsCarryForward)); return true; });
    }

    [Fact]
    public async Task Payroll_finalized_months_are_frozen_corrections_reverse_and_payslips_are_private()
    {
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/payroll/employees")).StatusCode);

        var emps = await Ok<List<EmployeePayRow>>(acc.GetAsync("/api/v1/payroll/employees"));
        Assert.All(emps, e => Assert.NotNull(e.Current));
        var me = emps.Single(e => e.FullName == "Demo Teacher");
        var bad = new SaveSalaryStructureRequest(me.EmployeeId, me.EmployeeType, new(2026, 6, 1), 40000, [], null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await acc.PostAsJsonAsync("/api/v1/payroll/structures", bad, J)).StatusCode);        // June is finalized
        Assert.Equal(HttpStatusCode.BadRequest, (await acc.PostAsJsonAsync("/api/v1/payroll/structures", bad with { EffectiveFrom = new(2027, 1, 15) }, J)).StatusCode);

        var oct = await Ok<PayrollMonthView>(acc.GetAsync("/api/v1/payroll/months/2026/10"));
        Assert.Equal("Paid", oct.Status);
        Assert.Equal(oct.Totals.Net, oct.Totals.Paid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await acc.PostAsync("/api/v1/payroll/months/2026/10/finalize", null)).StatusCode);   // already finalized

        // Correct the demo teacher's October salary after adding an allowance: original reversed, a new row added.
        var line = oct.Lines.Single(l => l.FullName == "Demo Teacher" && l.Status == "Paid");
        await Ok<PayrollMonthView>(acc.PostAsJsonAsync("/api/v1/payroll/months/2026/10/adjustments", new AddAdjustmentRequest(me.EmployeeId, me.EmployeeType, "Invigilation allowance", 1500), J));
        oct = await Ok<PayrollMonthView>(acc.PostAsJsonAsync($"/api/v1/payroll/salaries/{line.SalaryId}/correct", new CorrectSalaryRequest("Invigilation allowance missed"), J));
        var mine = oct.Lines.Where(l => l.EmployeeId == me.EmployeeId).ToList();
        Assert.Equal(3, mine.Count);
        Assert.Contains(mine, l => l.Status == "Reversal" && l.NetPay == -line.NetPay);
        var fresh = mine.Single(l => l.Status == "Finalized");
        Assert.Equal(line.NetPay + 1500, fresh.NetPay);
        Assert.True(fresh.IsCorrection);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await acc.PostAsJsonAsync($"/api/v1/payroll/salaries/{line.SalaryId}/correct", new CorrectSalaryRequest("again"), J)).StatusCode);
        oct = await Ok<PayrollMonthView>(acc.PostAsJsonAsync("/api/v1/payroll/months/2026/10/pay", new PaySalariesRequest(new(2026, 12, 1), "NEFT arrears", [fresh.SalaryId!.Value]), J));
        Assert.Equal("Paid", oct.Status);

        // Payslips: own only.
        var slips = await Ok<List<MyPayslip>>(teacher.GetAsync("/api/v1/payroll/my-payslips"));
        Assert.Contains(slips, s => s.Month == 10 && s.IsReversed);
        Assert.Equal(HttpStatusCode.OK, (await teacher.GetAsync($"/api/v1/payroll/salaries/{fresh.SalaryId}/payslip/pdf")).StatusCode);
        var other = oct.Lines.First(l => l.EmployeeId != me.EmployeeId && l.SalaryId != null);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync($"/api/v1/payroll/salaries/{other.SalaryId}/payslip")).StatusCode);
        Assert.Empty(await Ok<List<MyPayslip>>((await api.ClientForAsync(Demo, "parent@demo-school.in")).GetAsync("/api/v1/payroll/my-payslips")));
        _ = cashier;

        // The current month is open: a preview, not finalizable before its last day.
        var now = DateTime.UtcNow.AddHours(5.5);
        var open = await Ok<PayrollMonthView>(acc.GetAsync($"/api/v1/payroll/months/{now.Year}/{now.Month}"));
        Assert.Equal("Open", open.Status);
        Assert.Equal(DateTime.DaysInMonth(now.Year, now.Month) == now.Day, open.CanFinalize);
        Assert.Contains(open.Lines.Single(l => l.EmployeeId == me.EmployeeId).Lines, l => l.Label == "Exam duty allowance");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            (await acc.GetAsync("/api/v1/payroll/months/2026/10/export")).Content.Headers.ContentType?.MediaType);
    }
}
