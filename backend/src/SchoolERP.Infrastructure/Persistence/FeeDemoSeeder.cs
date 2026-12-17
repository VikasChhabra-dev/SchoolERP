using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payroll;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo fees and payroll for the dev school, written through the real services (so the ledger, receipts, counters and
/// immutable salary rows are exactly what the app would produce). History is back-dated with the seeding-only clock:
/// structures in April, quarterly collections at realistic dates (some late, with late fees), one bounced cheque, an
/// open counter today, a leaving settlement with a refund waiting for approval, and payroll finalized April–November.
/// </summary>
internal static class FeeDemoSeeder
{
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);

    private static void At(DateOnly day, int hour = 10, int minute = 0) => AtLocal(day.ToDateTime(new TimeOnly(hour, minute)));

    private static void AtLocal(DateTime local) => SystemClock.SeedOverride.Value = DateTime.SpecifyKind(local - Ist, DateTimeKind.Utc);

    public static async Task SeedAsync(ScopeExtensions.SchoolScope scope, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var ctx = scope.Get<ExecutionContextOverride>();
        var users = await db.Users.Where(u => u.Email != null).ToDictionaryAsync(u => u.Email!, u => u.Id, ct);
        Guid accountant = users["accounts@demo-school.in"], cashier = users["cashier@demo-school.in"];
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow + Ist);
        try
        {
            await SetupAsync(scope, ctx, accountant, users["transport@demo-school.in"], session, today, ct);
            await CollectAsync(scope, ctx, accountant, cashier, session, today, ct);
            At(new DateOnly(2026, 10, 31), 12);
            await TransportDemoSeeder.LaterAsync(scope, users["transport@demo-school.in"], ct);
            await SettlementAsync(scope, ctx, accountant, today, ct);
            await OnlineAsync(scope, ctx, users, today, ct);
            await PayrollAsync(scope, ctx, accountant, today, ct);
        }
        finally
        {
            SystemClock.SeedOverride.Value = null;
            ctx.ActAs(null);
        }
        // Bring late fees to today and mark the job as done for today.
        await scope.Get<DemandEngine>().ApplyLateFeesAsync(null, ct);
        db.SchoolSettings.Add(new SchoolSetting { Key = Jobs.LateFeeJob.LastRunKey, Value = Jobs.LateFeeJob.Marker(today) });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SetupAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Guid accountant, Guid transportManager, AcademicSession session, DateOnly realToday, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var setup = scope.Get<FeeSetupService>();
        var accounts = scope.Get<StudentFeeService>();
        ctx.ActAs(accountant);
        At(new DateOnly(2026, 3, 20));

        var heads = new Dictionary<string, FeeHeadView>();
        foreach (var (code, name, refundable, optional, order) in new[]
                 {
                     ("TUITION", "Tuition fee", false, false, 1), ("ANNUAL", "Annual charges", false, false, 2), ("EXAM", "Examination fee", false, false, 3),
                     ("COMPUTER", "Computer lab fee", false, false, 4), ("TRANSPORT", "Transport fee", false, true, 5), ("SECURITY", "Security deposit (refundable)", true, false, 6),
                     ("ID_CARD", "ID card / diary replacement", false, false, 7)
                 })
            heads[code] = await setup.SaveHeadAsync(null, new SaveFeeHeadRequest(code, name, refundable, optional, order), ct);

        var rule = await setup.SaveRuleAsync(null, new SaveLateFeeRuleRequest("Standard late fee", LateFeeType.PerDay, 10, 10, 500, true), ct);
        await setup.SaveRuleAsync(null, new SaveLateFeeRuleRequest("Flat ₹100", LateFeeType.Fixed, 100, 7, null, false), ct);
        await setup.SaveDiscountAsync(null, new SaveDiscountRequest("Sibling discount", ConcessionKind.Sibling, DiscountType.Percentage, 10, heads["TUITION"].Id, true), ct);
        await setup.SaveDiscountAsync(null, new SaveDiscountRequest("Merit scholarship", ConcessionKind.Scholarship, DiscountType.Percentage, 25, heads["TUITION"].Id, true), ct);
        await setup.SaveDiscountAsync(null, new SaveDiscountRequest("Staff ward", ConcessionKind.StaffWard, DiscountType.Fixed, 6000, null, true), ct);

        var quarters = new[] { ("Quarter 1 (Apr–Jun)", new DateOnly(2026, 4, 10)), ("Quarter 2 (Jul–Sep)", new DateOnly(2026, 7, 10)),
            ("Quarter 3 (Oct–Dec)", new DateOnly(2026, 10, 10)), ("Quarter 4 (Jan–Mar)", new DateOnly(2027, 1, 10)) };
        var classes = await db.Classes.OrderBy(c => c.DisplayOrder).ToListAsync(ct);
        foreach (var c in classes)
        {
            var items = new List<StructureItemDto>
            {
                new(heads["TUITION"].Id, 1500 + 150 * c.DisplayOrder, FeeFrequency.Monthly),
                new(heads["ANNUAL"].Id, 4000 + 250 * c.DisplayOrder, FeeFrequency.Annual),
                new(heads["EXAM"].Id, c.DisplayOrder <= 3 ? 600 : 1200, FeeFrequency.HalfYearly),
                new(heads["TRANSPORT"].Id, 1400, FeeFrequency.Monthly)
            };
            if (c.DisplayOrder >= 5) items.Add(new(heads["COMPUTER"].Id, 300, FeeFrequency.Monthly));
            await setup.SaveStructureAsync(null, new SaveStructureRequest(session.Id, c.Id, null, $"{c.Name} fees {session.Name}", items,
                quarters.Select(q => new InstallmentDto(null, q.Item1, q.Item2, 0, 25, rule.Id)).ToList()), ct);
        }

        At(new DateOnly(2026, 4, 1), 9);
        foreach (var st in await setup.StructuresAsync(session.Id, ct)) await setup.GenerateAsync(st.Id, ct);

        // Transport for about a third of the students; concessions; security deposit for new nursery admissions.
        var students = await db.StudentEnrollments.Where(e => e.AcademicSessionId == session.Id && e.IsCurrent)
            .OrderBy(e => e.Section.Class.DisplayOrder).ThenBy(e => e.Section.Name).ThenBy(e => e.RollNumber)
            .Select(e => new { e.StudentId, e.Student.FirstName, e.Student.LastName, Cls = e.Section.Class.Name, Sec = e.Section.Name, e.RollNumber }).ToListAsync(ct);
        // Transport (Phase 13): routes and stops, then riders; the transport head's dues follow each rider's stop fee and months.
        await TransportDemoSeeder.SetupAsync(scope, transportManager, realToday, ct);
        await TransportDemoSeeder.AssignAsync(scope, transportManager, students.Where((_, i) => i % 3 == 1).Select(s => s.StudentId).ToList(),
            students.First(s => s.FirstName == "Aarav" && s.LastName == "Parent").StudentId, students.First(s => s.FirstName == "Diya" && s.LastName == "Parent").StudentId, ct);
        ctx.ActAs(accountant);

        At(new DateOnly(2026, 4, 2), 11);
        var diya = students.First(s => s.FirstName == "Diya" && s.LastName == "Parent");
        await accounts.AddConcessionAsync(diya.StudentId, new AddConcessionRequest(null, ConcessionKind.Sibling, DiscountType.Percentage, 10, heads["TUITION"].Id,
            "Younger sibling of Aarav (Class 6 A)"), ct);
        foreach (var s in students.Where(s => s.Cls == "Class 10" && s.RollNumber is 3 or 7).Concat(students.Where(s => s.Cls == "Class 12" && s.RollNumber == 2)))
            await accounts.AddConcessionAsync(s.StudentId, new AddConcessionRequest(null, ConcessionKind.Scholarship, DiscountType.Percentage, 25, heads["TUITION"].Id,
                "Merit scholarship: above 90% in the board/annual exam"), ct);
        foreach (var s in students.Where(s => s.Cls == "Class 6" && s.Sec == "B" && s.RollNumber is 4 or 9))
            await accounts.AddConcessionAsync(s.StudentId, new AddConcessionRequest(null, ConcessionKind.StaffWard, DiscountType.Fixed, 6000, null, "Ward of a staff member"), ct);
        foreach (var s in students.Where(s => s.Cls == "Nursery"))
            await accounts.AddChargeAsync(s.StudentId, new AddChargeRequest(heads["SECURITY"].Id, 5000, new DateOnly(2026, 4, 10), "New admission"), ct);
    }

    private static async Task CollectAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Guid accountant, Guid cashier, AcademicSession session, DateOnly today, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var collection = scope.Get<CollectionService>();
        var students = await db.StudentEnrollments.Where(e => e.AcademicSessionId == session.Id && e.IsCurrent)
            .OrderBy(e => e.Section.Class.DisplayOrder).ThenBy(e => e.Section.Name).ThenBy(e => e.RollNumber)
            .Select(e => new { e.StudentId, e.Student.FirstName, e.Student.LastName, Cls = e.Section.Class.Name, Sec = e.Section.Name, e.RollNumber }).ToListAsync(ct);
        var aarav = students.First(s => s.FirstName == "Aarav" && s.LastName == "Parent").StudentId;
        var advancePayer = students.First(s => s.Cls == "Class 10" && s.Sec == "B" && s.RollNumber == 5).StudentId;
        var rnd = new Random(77);
        var modes = new[] { PaymentMode.Cash, PaymentMode.Cash, PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Upi, PaymentMode.Cheque, PaymentMode.Cash, PaymentMode.BankTransfer, PaymentMode.Cash, PaymentMode.Upi };
        var banks = new[] { "State Bank of India", "HDFC Bank", "Punjab National Bank", "ICICI Bank" };

        // (student, date, amount: null = everything due by then, decimal = part payment)
        var plan = new List<(Guid Student, DateOnly Date, decimal? Amount, DateOnly DueBy)>();
        var dues = new[] { new DateOnly(2026, 4, 10), new DateOnly(2026, 7, 10), new DateOnly(2026, 10, 10) };
        for (var q = 0; q < 3; q++)
        {
            var share = q switch { 0 => 0.95, 1 => 0.88, _ => 0.72 };
            foreach (var s in students)
            {
                if (s.StudentId == aarav && q == 2) { plan.Add((s.StudentId, new DateOnly(2026, 10, 8), 5000, dues[q])); continue; }
                if (s.StudentId == advancePayer && q == 1) { plan.Add((s.StudentId, new DateOnly(2026, 7, 6), null, new DateOnly(2027, 1, 10))); continue; }
                if (s.StudentId == advancePayer && q == 2) continue;
                if (s.StudentId != aarav && rnd.NextDouble() > share) continue;
                var roll = rnd.NextDouble();
                var offset = roll < 0.72 ? -rnd.Next(1, 10) : roll < 0.88 ? rnd.Next(0, 10) : rnd.Next(12, 30);
                var day = dues[q].AddDays(offset);
                if (day.DayOfWeek == DayOfWeek.Sunday) day = day.AddDays(1);
                if (day >= today) continue;
                plan.Add((s.StudentId, day, rnd.NextDouble() < 0.05 ? 3000 : null, dues[q]));
            }
        }

        Guid? bounced = null;
        var dayIndex = 0;
        foreach (var day in plan.GroupBy(p => p.Date).OrderBy(g => g.Key))
        {
            ctx.ActAs(cashier);
            At(day.Key, 9, 30);
            var shift = await collection.OpenShiftAsync(new OpenShiftRequest(2000), ct);
            var minute = 0;
            foreach (var p in day)
            {
                At(day.Key, 10 + minute / 60, minute % 60);
                minute += rnd.Next(4, 15);
                var due = await db.FeeDemands.Where(d => d.StudentId == p.Student && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid) && d.DueDate <= p.DueBy)
                    .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount), ct) ?? 0;
                // Late fees are added when the cashier opens the account, so ask the service for the amount after that.
                await scope.Get<StudentFeeService>().RefreshLateFeesAsync(p.Student, ct);
                due = await db.FeeDemands.Where(d => d.StudentId == p.Student && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid) && d.DueDate <= p.DueBy)
                    .SumAsync(d => (decimal?)(d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount), ct) ?? 0;
                var amount = Math.Min(p.Amount ?? due, due);
                if (amount <= 0) continue;
                var mode = modes[rnd.Next(modes.Length)];
                var receipt = await collection.CollectAsync(p.Student, new CollectRequest(amount, mode,
                    mode == PaymentMode.Cash ? null : mode == PaymentMode.Cheque ? $"{rnd.Next(100000, 999999)}" : $"{(mode == PaymentMode.Upi ? "UPI" : "UTR")}{rnd.NextInt64(100000000000, 999999999999)}",
                    mode == PaymentMode.Cheque ? banks[rnd.Next(banks.Length)] : null, null, null, Guid.NewGuid().ToString("N")), ct);
                if (bounced is null && mode == PaymentMode.Cheque && day.Key.Month == 10) bounced = receipt.Id;
            }
            var view = (await collection.ShiftsAsync(day.Key, day.Key, ct)).First(s => s.Id == shift.Id);
            At(day.Key, 17, 30);
            await collection.CloseShiftAsync(shift.Id, new CloseShiftRequest(view.ExpectedCash - (dayIndex++ == 3 ? 100 : 0)), ct);
            ctx.ActAs(accountant);
            At(day.Key, 18);
            await collection.VerifyShiftAsync(shift.Id, ct);
        }

        // A cheque bounced a week later: the accountant cancels that receipt (dues reopen; ledger reversal; audit log).
        if (bounced is { } rid)
        {
            var issued = await db.FeeReceipts.Where(r => r.Id == rid).Select(r => r.IssuedAt).FirstAsync(ct);
            ctx.ActAs(accountant);
            At(DateOnly.FromDateTime(issued + Ist).AddDays(7), 12);
            await collection.CancelReceiptAsync(rid, new ReasonRequest("Cheque returned unpaid by the bank (insufficient funds)"), ct);
        }

        // Today: the cashier's counter is open with a few receipts.
        ctx.ActAs(cashier);
        SystemClock.SeedOverride.Value = null;
        var now = DateTime.UtcNow + Ist;
        if (now.Hour >= 8)
        {
            At(today, 9, 15);
            await collection.OpenShiftAsync(new OpenShiftRequest(1500), ct);
            var payers = await db.FeeDemands.Where(d => (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid) && d.DueDate < today && d.StudentId != aarav)
                .Select(d => d.StudentId).Distinct().OrderBy(x => x).Take(3).ToListAsync(ct);
            var minute = 0;
            foreach (var sid in payers)
            {
                var at = today.ToDateTime(new TimeOnly(9, 30)).AddMinutes(minute += 20);
                if (at > now) break;
                AtLocal(at);
                await scope.Get<StudentFeeService>().RefreshLateFeesAsync(sid, ct);
                var due = await db.FeeDemands.Where(d => d.StudentId == sid && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid) && d.DueDate < today)
                    .SumAsync(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount, ct);
                await collection.CollectAsync(sid, new CollectRequest(due, PaymentMode.Cash, null, null, null, "Paid at the counter", Guid.NewGuid().ToString("N")), ct);
            }
        }
        SystemClock.SeedOverride.Value = null;
    }

    private static async Task SettlementAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Guid accountant, DateOnly today, CancellationToken ct)
    {
        // A Class 10 B student who paid the whole year in July is moving away: the settlement asks for the January quarter back.
        var db = scope.Get<AppDbContext>();
        var student = await db.StudentEnrollments.Where(e => e.IsCurrent && e.Section.Class.Name == "Class 10" && e.Section.Name == "B" && e.RollNumber == 5)
            .Select(e => e.StudentId).FirstAsync(ct);
        ctx.ActAs(accountant);
        At(today.AddDays(-2), 11);
        await scope.Get<SettlementService>().SettleAsync(student, new SettleRequest(new DateOnly(2026, 12, 31), false, true, "Family relocating to Bengaluru; TC to be issued on 31 Dec."), ct);
    }

    /// <summary>
    /// Online payments through the development gateway simulator (Razorpay-style keys "sim_…", test mode): a normal payment,
    /// a payment for dues the counter collected meanwhile (kept as an advance, flagged for review), a failed attempt, an
    /// abandoned checkout, and an imported settlement report.
    /// </summary>
    private static async Task OnlineAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Dictionary<string, Guid> users, DateOnly today, CancellationToken ct)
    {
        var sim = scope.Get<IServiceProvider>().GetService(typeof(IGatewaySimulator)) as IGatewaySimulator;
        if (sim is null) return;   // simulator off: leave online payment unconfigured
        var db = scope.Get<AppDbContext>();
        var cfgs = scope.Get<GatewayConfigService>();
        ctx.ActAs(users["admin@demo-school.in"]);
        At(today.AddDays(-10), 10);
        await cfgs.SaveAsync(Domain.Enums.PaymentGateway.Cashfree, new SaveGatewayConfigRequest(false, false, true, "sim_cf_demo", "sim_cf_secret_demo_key", null), ct);
        await cfgs.SaveAsync(Domain.Enums.PaymentGateway.Razorpay, new SaveGatewayConfigRequest(true, true, true, "sim_rzp_demo", "sim_rzp_secret_demo_key", "sim_rzp_webhook_secret"), ct);
        await cfgs.TestAsync(Domain.Enums.PaymentGateway.Razorpay, ct);

        var family = await db.Students.Where(s => s.LastName == "Parent").ToDictionaryAsync(s => s.FirstName, s => s.Id, ct);
        Guid aarav = family["Aarav"], diya = family["Diya"];
        var online = scope.Get<OnlinePaymentService>();
        var creds = cfgs.Credentials((await cfgs.ForAsync(Domain.Enums.PaymentGateway.Razorpay, ct))!);
        async Task<TransactionResult> Pay(Guid student, IReadOnlyList<Guid>? demands, bool success, bool webhookToo)
        {
            ctx.ActAs(users["parent@demo-school.in"]);
            var start = await online.CreateOrderAsync(new CreateOrderRequest(student, demands), ct);
            var t = await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == start.TransactionId, ct);
            var (pid, sig) = sim.Complete(t.Gateway, creds, t.GatewayOrderId, success);
            var res = await online.VerifyAsync(new VerifyRequest(t.Id, pid, t.GatewayOrderId, sig), ct);
            if (webhookToo)
            {
                var hook = sim.Webhook(t.Gateway, creds, t.GatewayOrderId, pid, success);
                await online.HandleWebhookAsync(t.Gateway, hook.Body, hook.Headers, ct);
            }
            return res;
        }
        Guid[] Q4(Guid student) => db.FeeDemands.Where(d => d.StudentId == student && d.DueDate >= today && (d.Status == Domain.Enums.DemandStatus.Unpaid || d.Status == Domain.Enums.DemandStatus.PartiallyPaid))
            .OrderBy(d => d.DueDate).Select(d => d.Id).ToArray();

        // 1. Diya's January quarter paid online in advance (verify, then the webhook arrives and finds it already recorded).
        At(today.AddDays(-7), 20, 15);
        var diyaQ4 = Q4(diya);
        if (diyaQ4.Length > 0) await Pay(diya, diyaQ4, true, true);

        // 2. Aarav's January quarter: the parent starts paying online, the same dues are paid at the counter, then the online
        //    payment completes. The money is kept as an advance and flagged for the office to refund or apply.
        At(today.AddDays(-5), 11);
        var aaravQ4 = Q4(aarav);
        if (aaravQ4.Length > 0)
        {
            ctx.ActAs(users["parent@demo-school.in"]);
            var start = await online.CreateOrderAsync(new CreateOrderRequest(aarav, aaravQ4), ct);
            var t = await db.PaymentTransactions.AsNoTracking().FirstAsync(x => x.Id == start.TransactionId, ct);
            ctx.ActAs(users["cashier@demo-school.in"]);
            At(today.AddDays(-5), 11, 20);
            var collection = scope.Get<CollectionService>();
            var shift = await collection.OpenShiftAsync(new OpenShiftRequest(1000), ct);
            var due = await db.FeeDemands.Where(d => aaravQ4.Contains(d.Id)).SumAsync(d => d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount, ct);
            await collection.CollectAsync(aarav, new CollectRequest(due, Domain.Enums.PaymentMode.Cash, null, null, aaravQ4, "Paid at the counter", Guid.NewGuid().ToString("N")), ct);
            await collection.CloseShiftAsync(shift.Id, new CloseShiftRequest(1000 + due), ct);
            At(today.AddDays(-5), 11, 35);
            ctx.ActAs(users["parent@demo-school.in"]);
            var (pid, sig) = sim.Complete(t.Gateway, creds, t.GatewayOrderId, true);
            await online.VerifyAsync(new VerifyRequest(t.Id, pid, t.GatewayOrderId, sig), ct);
        }

        // 3. A failed attempt (card declined) and 4. an abandoned checkout for Aarav's overdue quarter.
        At(today.AddDays(-3), 9, 40);
        await Pay(aarav, null, false, true);
        At(today.AddDays(-1), 21, 5);
        ctx.ActAs(users["parent@demo-school.in"]);
        await online.CreateOrderAsync(new CreateOrderRequest(aarav, null), ct);

        // Settlement report from the gateway two days after the first payment (with the gateway's fee and GST), plus a stray row.
        ctx.ActAs(users["accounts@demo-school.in"]);
        At(today.AddDays(-2), 10);
        var settled = await db.PaymentTransactions.AsNoTracking().Where(x => x.Status == Domain.Enums.PaymentStatus.Success).OrderBy(x => x.VerifiedAt).ToListAsync(ct);
        var csv = new System.Text.StringBuilder("entity_id,type,debit,credit,amount,currency,fee,tax,settlement_id,settled_at\n");
        foreach (var x in settled.Take(1))
        {
            var amt = x.CapturedAmount ?? x.Amount; var fee = Math.Round(amt * 0.02m, 2); var tax = Math.Round(fee * 0.18m, 2);
            csv.Append($"{x.GatewayPaymentId},payment,0,{amt - fee - tax},{amt},INR,{fee},{tax},setl_sim_001,{today.AddDays(-5):yyyy-MM-dd}\n");
        }
        csv.Append($"pay_sim_notours,payment,0,1960,2000,INR,40,7.2,setl_sim_001,{today.AddDays(-5):yyyy-MM-dd}\n");
        await scope.Get<ReconciliationService>().ImportAsync(Domain.Enums.PaymentGateway.Razorpay, "razorpay-settlement-recon.csv",
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes(csv.ToString())), false, ct);
    }

    private static async Task PayrollAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Guid accountant, DateOnly today, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var payroll = scope.Get<PayrollService>();
        ctx.ActAs(accountant);
        At(new DateOnly(2026, 3, 25));
        var rnd = new Random(31);
        foreach (var e in await payroll.EmployeesWithPayAsync(ct))
        {
            var basic = e.EmployeeType == EmployeeType.Teacher ? 28000 + 1000 * rnd.Next(0, 18) : 14000 + 500 * rnd.Next(0, 16);
            var comps = new List<SalaryComponent>
            {
                new("HRA", SalaryComponentKind.Earning, true, 40), new("Dearness allowance", SalaryComponentKind.Earning, true, 12),
                new("Conveyance", SalaryComponentKind.Earning, false, 1600), new("Provident fund", SalaryComponentKind.Deduction, true, 12),
                new("Professional tax", SalaryComponentKind.Deduction, false, 200)
            };
            await payroll.SaveStructureAsync(null, new SaveSalaryStructureRequest(e.EmployeeId, e.EmployeeType, new DateOnly(2026, 4, 1), basic, comps, null), ct);
        }
        var staff = await db.Staff.Select(s => s.Id).ToListAsync(ct);
        for (var m = new DateOnly(2026, 4, 1); m.AddMonths(1) <= today; m = m.AddMonths(1))
        {
            if (m.Month == 11)
                foreach (var id in staff) await payroll.AddAdjustmentAsync(2026, 11, new AddAdjustmentRequest(id, EmployeeType.Staff, "Diwali bonus", 3000), ct);
            At(m.AddMonths(1), 11);
            await payroll.FinalizeAsync(m.Year, m.Month, ct);
            At(m.AddMonths(1).AddDays(1), 15);
            await payroll.PayAsync(m.Year, m.Month, new PaySalariesRequest(m.AddMonths(1).AddDays(1), $"NEFT batch {m:MMM-yyyy}", null), ct);
        }
        // December: an arrears adjustment for the demo teacher waits in the open month.
        var teacher = await db.Teachers.Where(t => t.Email == "teacher@demo-school.in").Select(t => t.Id).FirstAsync(ct);
        await payroll.AddAdjustmentAsync(today.Year, today.Month, new AddAdjustmentRequest(teacher, EmployeeType.Teacher, "Exam duty allowance", 2500), ct);
    }
}
