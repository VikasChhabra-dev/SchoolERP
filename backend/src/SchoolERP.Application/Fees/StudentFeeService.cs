using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

using P = PermissionCatalog.Codes;

/// <summary>A student's fee account: dues, payments, concessions, optional heads, one-off charges, waivers and the ledger.</summary>
public sealed class StudentFeeService(IAppDbContext db, FeeAccess access, DemandEngine engine, FeePosting posting, AttendanceCalendar calendar, IClock clock,
    IValidator<AddConcessionRequest> concessionValidator, IValidator<AddChargeRequest> chargeValidator, IValidator<WaiveRequest> waiveValidator,
    IValidator<ReasonRequest> reasonValidator)
{
    public async Task<StudentFeeAccount> AccountAsync(Guid studentId, CancellationToken ct)
    {
        await access.EnsureCanSeeAsync(studentId, ct);
        var student = await db.Students.AsNoTracking().FirstAsync(s => s.Id == studentId, ct);
        var current = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var enrollment = await db.StudentEnrollments.AsNoTracking().Where(e => e.StudentId == studentId)
            .OrderByDescending(e => e.AcademicSession.StartDate).ThenByDescending(e => e.IsCurrent)
            .Select(e => new { e.AcademicSessionId, ClassName = e.Section.Class.Name, SectionName = e.Section.Name, e.RollNumber }).FirstOrDefaultAsync(ct);
        var parent = await db.ParentStudentMappings.AsNoTracking().Where(m => m.StudentId == studentId).OrderByDescending(m => m.IsPrimaryContact)
            .Select(m => new { m.Parent.FullName, m.Parent.Mobile, m.Relationship }).ToListAsync(ct);
        var sessionId = current?.Id ?? enrollment?.AcademicSessionId;
        var assignment = sessionId is null ? null : await db.StudentFeeAssignments.AsNoTracking().Where(a => a.StudentId == studentId && a.AcademicSessionId == sessionId && a.IsActive)
            .Select(a => new { a.FeeStructureId, a.FeeStructure.Name, a.OptionalCategoryIdsJson }).FirstOrDefaultAsync(ct);

        var demands = await DemandsAsync(studentId, sessionId, ct);
        var payments = await PaymentsAsync(studentId, ct);
        var heads = await db.FeeCategories.AsNoTracking().IgnoreQueryFilters().Where(h => h.SchoolId == student.SchoolId).ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        var approvers = await UserNamesAsync(ct);
        var concessions = sessionId is null ? [] : (await db.FeeConcessions.AsNoTracking().Where(c => c.StudentId == studentId && c.AcademicSessionId == sessionId)
            .OrderByDescending(c => c.IsActive).ThenByDescending(c => c.CreatedAt).ToListAsync(ct))
            .Select(c => new ConcessionView(c.Id, c.Kind, c.Type, c.Value, c.FeeCategoryId, c.FeeCategoryId is { } h && heads.TryGetValue(h, out var hn) ? hn : null,
                c.Reason, approvers.GetValueOrDefault(c.ApprovedBy), c.IsActive, c.CreatedAt)).ToList();

        var optional = new List<OptionalHeadView>();
        if (assignment is not null)
        {
            var opted = DemandEngine.OptionalIds(assignment.OptionalCategoryIdsJson);
            var items = await db.FeeStructureItems.AsNoTracking().Where(i => i.FeeStructureId == assignment.FeeStructureId && (i.IsOptional || i.FeeCategory.IsOptional))
                .Select(i => new { i.FeeCategoryId, i.FeeCategory.Name, i.Amount, i.Frequency }).ToListAsync(ct);
            optional = items.Select(i => new OptionalHeadView(i.FeeCategoryId, i.Name, FeeMath.AnnualAmount(i.Amount, i.Frequency), opted.Contains(i.FeeCategoryId))).ToList();
        }
        var refunds = access.IsOffice ? await RefundsForAsync(studentId, ct) : [];
        var exempt = await db.LateFeeExemptions.AnyAsync(e => e.StudentId == studentId && e.FeeDemandId == null, ct);
        var siblings = await db.ParentStudentMappings.AnyAsync(m => m.StudentId == studentId &&
            db.ParentStudentMappings.Any(o => o.ParentId == m.ParentId && o.StudentId != studentId && o.Student.Status == StudentStatus.Active), ct);

        return new StudentFeeAccount(studentId, StudentService.FullName(student), student.AdmissionNumber, enrollment?.ClassName, enrollment?.SectionName, enrollment?.RollNumber,
            student.Status, student.WithdrawnOn, parent.FirstOrDefault(p => p.Relationship == "Father")?.FullName ?? parent.FirstOrDefault()?.FullName, parent.FirstOrDefault()?.Mobile,
            sessionId, current?.Name, assignment?.FeeStructureId, assignment?.Name, await SummaryOfAsync(demands, ct), demands, payments, concessions, optional, refunds, exempt, siblings,
            access.Has(P.FeesCollect), access.Has(P.FeesConfigure), access.Has(P.FeesConcession), access.Has(P.ReceiptsCancel), access.Has(P.FeesRefundRequest));
    }

    /// <summary>Open demands from any session plus everything in the given session (paid, waived, cancelled included).</summary>
    internal async Task<List<DemandView>> DemandsAsync(Guid studentId, Guid? sessionId, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var exemptAll = await db.LateFeeExemptions.AnyAsync(e => e.StudentId == studentId && e.FeeDemandId == null, ct);
        var exemptDemands = await db.LateFeeExemptions.Where(e => e.StudentId == studentId && e.FeeDemandId != null).Select(e => e.FeeDemandId!.Value).ToListAsync(ct);
        var rows = await db.FeeDemands.AsNoTracking().Where(d => d.StudentId == studentId && (d.AcademicSessionId == sessionId || DemandEngine.Open.Contains(d.Status)))
            .Select(d => new
            {
                d, Head = d.FeeCategory.Name, Session = db.AcademicSessions.Where(s => s.Id == d.AcademicSessionId).Select(s => s.Name).First(),
                Inst = db.FeeInstallments.Where(i => i.Id == d.FeeInstallmentId).Select(i => new { i.Name, i.Sequence }).FirstOrDefault()
            }).ToListAsync(ct);
        return rows.OrderBy(r => r.d.DueDate).ThenBy(r => r.Inst?.Sequence ?? 99).ThenBy(r => r.Head)
            .Select(r => new DemandView(r.d.Id, r.d.FeeCategoryId, r.Head, r.d.Description, r.d.FeeInstallmentId, r.Inst?.Name, r.d.DueDate, r.d.GrossAmount, r.d.DiscountAmount,
                r.d.LateFeeAmount, r.d.NetAmount, r.d.PaidAmount, DemandEngine.Open.Contains(r.d.Status) ? r.d.Outstanding : 0, r.d.Status,
                DemandEngine.Open.Contains(r.d.Status) && r.d.DueDate < today, r.d.IsCarryForward, exemptAll || exemptDemands.Contains(r.d.Id), r.Session)).ToList();
    }

    internal async Task<FeeSummary> SummaryOfAsync(IReadOnlyList<DemandView> demands, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var live = demands.Where(d => !DemandEngine.Closed.Contains(d.Status)).ToList();
        var open = live.Where(d => d.Outstanding > 0).ToList();
        var next = open.Where(d => d.DueDate >= today).OrderBy(d => d.DueDate).FirstOrDefault()?.DueDate;
        return new FeeSummary(live.Sum(d => d.Gross), live.Sum(d => d.Discount), live.Sum(d => d.LateFee), live.Sum(d => d.Paid), open.Sum(d => d.Outstanding),
            open.Where(d => d.DueDate < today).Sum(d => d.Outstanding), next, next is null ? 0 : open.Where(d => d.DueDate == next).Sum(d => d.Outstanding));
    }

    internal async Task<List<PaymentView>> PaymentsAsync(Guid studentId, CancellationToken ct)
    {
        var users = await UserNamesAsync(ct);
        var rows = await db.FeePayments.AsNoTracking().Where(p => p.StudentId == studentId)
            .Select(p => new
            {
                p.Id, p.PaidAt, p.Amount, p.Mode, p.InstrumentNumber, p.CollectedByUserId, p.ReversalOfPaymentId,
                Receipt = db.FeeReceipts.Where(r => r.FeePaymentId == p.Id).Select(r => new { r.Id, r.ReceiptNumber, r.IsCancelled }).FirstOrDefault(),
                Refunded = db.FeeRefunds.Where(r => r.FeePaymentId == p.Id && r.Status == RefundStatus.Completed).Sum(r => (decimal?)r.Amount) ?? 0
            }).OrderByDescending(p => p.PaidAt).ToListAsync(ct);
        return rows.Select(p => new PaymentView(p.Id, p.Receipt?.Id, p.Receipt?.ReceiptNumber, p.PaidAt, p.Amount, p.Mode, p.InstrumentNumber, p.Receipt?.IsCancelled ?? false,
            p.ReversalOfPaymentId != null, p.CollectedByUserId is { } u ? users.GetValueOrDefault(u) : null, p.Refunded)).ToList();
    }

    internal async Task<List<RefundView>> RefundsForAsync(Guid? studentId, CancellationToken ct, RefundStatus? status = null)
    {
        var users = await UserNamesAsync(ct);
        var q = db.FeeRefunds.AsNoTracking().AsQueryable();
        if (studentId is { } sid) q = q.Where(r => r.StudentId == sid);
        if (status is { } st) q = q.Where(r => r.Status == st);
        var rows = await q.OrderByDescending(r => r.CreatedAt).Take(500)
            .Select(r => new
            {
                r, Student = db.Students.Where(s => s.Id == r.StudentId).Select(s => new { s.FirstName, s.LastName, s.AdmissionNumber }).First(),
                Receipt = db.FeeReceipts.Where(x => x.FeePaymentId == r.FeePaymentId).Select(x => x.ReceiptNumber).FirstOrDefault(), PayAmount = r.FeePayment.Amount, PayMode = r.FeePayment.Mode
            }).ToListAsync(ct);
        var uid = access.UserId;
        return rows.Select(x => new RefundView(x.r.Id, x.r.StudentId, string.IsNullOrWhiteSpace(x.Student.LastName) ? x.Student.FirstName : $"{x.Student.FirstName} {x.Student.LastName}",
            x.Student.AdmissionNumber, x.r.FeePaymentId, x.Receipt, x.PayAmount, x.r.Amount, x.r.Reason, x.r.Notes, x.r.Status, users.GetValueOrDefault(x.r.RequestedBy), x.r.CreatedAt,
            x.r.ApprovedBy is { } a ? users.GetValueOrDefault(a) : null, x.r.ApprovedAt, x.r.RejectionReason, x.r.RefundMode, x.r.RefundReference, x.r.CompletedAt, x.r.CancelDemands,
            x.r.Status == RefundStatus.Requested && access.Has(P.FeesRefundApprove) && x.r.RequestedBy != uid,
            x.r.Status == RefundStatus.Approved && (access.Has(P.FeesCollect) || access.Has(P.FeesRefundApprove)),
            x.PayMode, x.PayMode is PaymentMode.Razorpay or PaymentMode.Cashfree)).ToList();
    }

    internal async Task<Dictionary<Guid, string>> UserNamesAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

    public async Task<IReadOnlyList<LedgerRow>> LedgerAsync(Guid studentId, CancellationToken ct)
    {
        await access.EnsureCanSeeAsync(studentId, ct);
        var sessions = await db.AcademicSessions.AsNoTracking().IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rows = await db.StudentFeeLedgers.AsNoTracking().Where(l => l.StudentId == studentId).OrderBy(l => l.EntryDate).ThenBy(l => l.CreatedAt).ToListAsync(ct);
        decimal bal = 0;
        return rows.Select(l => { bal += l.Debit - l.Credit; return new LedgerRow(l.EntryDate, l.EntryType, l.Narration, l.Debit, l.Credit, bal, sessions.GetValueOrDefault(l.AcademicSessionId, "")); }).ToList();
    }

    // ---------------- Changes (each in one transaction; ledger posted with every change) ----------------

    private async Task<T> InTxAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        });
    }

    private async Task<Guid> SessionForAsync(Guid studentId, Guid? sessionId, CancellationToken ct)
    {
        if (sessionId is { } s) return s;
        return await db.AcademicSessions.Where(x => x.IsCurrent).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("Set a current academic session first.");
    }

    public async Task<StudentFeeAccount> SetOptionalHeadsAsync(Guid studentId, SetOptionalHeadsRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConfigure);
        await access.EnsureCanSeeAsync(studentId, ct);
        await InTxAsync(async () =>
        {
            var a = await db.StudentFeeAssignments.FirstOrDefaultAsync(x => x.StudentId == studentId && x.AcademicSessionId == req.AcademicSessionId && x.IsActive, ct)
                    ?? throw new BusinessRuleException("This student isn't on a fee structure for that session yet. Generate dues for their class first.");
            var allowed = await db.FeeStructureItems.Where(i => i.FeeStructureId == a.FeeStructureId && (i.IsOptional || i.FeeCategory.IsOptional)).Select(i => i.FeeCategoryId).ToListAsync(ct);
            if (req.HeadIds.Any(h => !allowed.Contains(h))) throw new BusinessRuleException("Only optional heads of the student's fee structure can be chosen.");
            a.OptionalCategoryIdsJson = System.Text.Json.JsonSerializer.Serialize(req.HeadIds.Distinct());
            await db.SaveChangesAsync(ct);
            var o = await engine.RecalculateAsync(studentId, req.AcademicSessionId, ct);
            if (o.Locked > 0) throw new BusinessRuleException("A head with payments can't be removed. Refund those payments first.");
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    public async Task<StudentFeeAccount> AddConcessionAsync(Guid studentId, AddConcessionRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConcession);
        await concessionValidator.ValidateAndThrowAsync(req, ct);
        await access.EnsureCanSeeAsync(studentId, ct);
        if (req.HeadId is { } h && !await db.FeeCategories.AnyAsync(c => c.Id == h, ct)) throw new NotFoundException("Fee head");
        var sessionId = await SessionForAsync(studentId, null, ct);
        await InTxAsync(async () =>
        {
            var c = new FeeConcession
            {
                StudentId = studentId, AcademicSessionId = sessionId, FeeDiscountId = req.DiscountId, Kind = req.Kind, Type = req.Type, Value = req.Value,
                FeeCategoryId = req.HeadId, Reason = req.Reason.Trim(), ApprovedBy = access.UserId
            };
            db.FeeConcessions.Add(c);
            posting.Audit("CONCESSION_GRANTED", nameof(FeeConcession), c.Id, null, new { req.Kind, req.Type, req.Value, req.HeadId, req.Reason });
            await db.SaveChangesAsync(ct);
            await engine.RecalculateAsync(studentId, sessionId, ct);
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    public async Task<StudentFeeAccount> RemoveConcessionAsync(Guid concessionId, ReasonRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConcession);
        await reasonValidator.ValidateAndThrowAsync(req, ct);
        var c = await db.FeeConcessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == concessionId, ct) ?? throw new NotFoundException("Concession");
        await InTxAsync(async () =>
        {
            var row = await db.FeeConcessions.FirstAsync(x => x.Id == concessionId, ct);
            if (!row.IsActive) throw new BusinessRuleException("This concession is already withdrawn.");
            row.IsActive = false;
            posting.Audit("CONCESSION_WITHDRAWN", nameof(FeeConcession), row.Id, new { row.Kind, row.Type, row.Value }, new { req.Reason });
            await db.SaveChangesAsync(ct);
            var o = await engine.RecalculateAsync(row.StudentId, row.AcademicSessionId, ct);
            return o;
        }, ct);
        return await AccountAsync(c.StudentId, ct);
    }

    public async Task<StudentFeeAccount> AddChargeAsync(Guid studentId, AddChargeRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConfigure);
        await chargeValidator.ValidateAndThrowAsync(req, ct);
        await access.EnsureCanSeeAsync(studentId, ct);
        var head = await db.FeeCategories.FirstOrDefaultAsync(c => c.Id == req.HeadId, ct) ?? throw new NotFoundException("Fee head");
        if (head.Code == FeeSetupService.CarryForwardCode) throw new BusinessRuleException("Previous dues are added by carry-forward, not by hand.");
        var sessionId = await SessionForAsync(studentId, null, ct);
        await InTxAsync(async () =>
        {
            var d = new FeeDemand
            {
                StudentId = studentId, AcademicSessionId = sessionId, FeeCategoryId = head.Id, GrossAmount = req.Amount, DueDate = req.DueDate,
                Description = $"{head.Name} · {req.Description.Trim()}", Status = DemandStatus.Unpaid
            };
            db.FeeDemands.Add(d);
            posting.Debit(studentId, sessionId, LedgerEntryType.Demand, d.GrossAmount, nameof(FeeDemand), d.Id, d.Description);
            posting.Audit("CHARGE_ADDED", nameof(FeeDemand), d.Id, null, new { req.HeadId, req.Amount, req.Description, req.DueDate });
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    /// <summary>Cancels a one-off charge added by mistake (only while nothing is paid on it).</summary>
    public async Task<StudentFeeAccount> CancelChargeAsync(Guid demandId, ReasonRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConfigure);
        await reasonValidator.ValidateAndThrowAsync(req, ct);
        var studentId = await db.FeeDemands.Where(d => d.Id == demandId).Select(d => (Guid?)d.StudentId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Due");
        await InTxAsync(async () =>
        {
            var d = await db.FeeDemands.FirstAsync(x => x.Id == demandId, ct);
            if (d.FeeInstallmentId is not null) throw new BusinessRuleException("Installment dues follow the fee structure. Change the structure or concessions instead.");
            if (!DemandEngine.Open.Contains(d.Status)) throw new BusinessRuleException("Only an open charge can be cancelled.");
            engine.Cancel(d, req.Reason.Trim());
            posting.Audit("CHARGE_CANCELLED", nameof(FeeDemand), d.Id, null, new { req.Reason });
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    public async Task<StudentFeeAccount> WaiveAsync(Guid demandId, WaiveRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConcession);
        await waiveValidator.ValidateAndThrowAsync(req, ct);
        var studentId = await db.FeeDemands.Where(d => d.Id == demandId).Select(d => (Guid?)d.StudentId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Due");
        await InTxAsync(async () =>
        {
            var d = await db.FeeDemands.FirstAsync(x => x.Id == demandId, ct);
            engine.Waive(d, req.Amount ?? d.Outstanding, req.Reason.Trim(), access.UserId);
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    /// <summary>Late-fee exemption for one due, or for all of the student's dues when <paramref name="demandId"/> is null.</summary>
    public async Task<StudentFeeAccount> ExemptLateFeeAsync(Guid studentId, Guid? demandId, ReasonRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConcession);
        await reasonValidator.ValidateAndThrowAsync(req, ct);
        await access.EnsureCanSeeAsync(studentId, ct);
        if (demandId is { } did && !await db.FeeDemands.AnyAsync(d => d.Id == did && d.StudentId == studentId, ct)) throw new NotFoundException("Due");
        await InTxAsync(async () =>
        {
            if (await db.LateFeeExemptions.AnyAsync(e => e.StudentId == studentId && e.FeeDemandId == demandId, ct)) return false;
            db.LateFeeExemptions.Add(new LateFeeExemption { StudentId = studentId, FeeDemandId = demandId, Reason = req.Reason.Trim(), ApprovedBy = access.UserId });
            posting.Audit("LATE_FEE_EXEMPTED", nameof(Student), studentId, null, new { demandId, req.Reason });
            await db.SaveChangesAsync(ct);
            await engine.ApplyLateFeesAsync(studentId, ct);
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    public async Task<StudentFeeAccount> RemoveExemptionAsync(Guid studentId, Guid? demandId, CancellationToken ct)
    {
        access.Require(P.FeesConcession);
        await InTxAsync(async () =>
        {
            var rows = await db.LateFeeExemptions.Where(e => e.StudentId == studentId && e.FeeDemandId == demandId).ToListAsync(ct);
            db.LateFeeExemptions.RemoveRange(rows);
            posting.Audit("LATE_FEE_EXEMPTION_REMOVED", nameof(Student), studentId, null, new { demandId });
            await db.SaveChangesAsync(ct);
            await engine.ApplyLateFeesAsync(studentId, ct);
            return true;
        }, ct);
        return await AccountAsync(studentId, ct);
    }

    /// <summary>Brings this student's late fees up to date (the counter does this before collecting).</summary>
    public async Task RefreshLateFeesAsync(Guid studentId, CancellationToken ct) =>
        await InTxAsync(async () => await engine.ApplyLateFeesAsync(studentId, ct), ct);

    /// <summary>
    /// Moves each student's unpaid balance from one session into the next as a "previous dues" demand. The old demands are
    /// marked carried forward (their balance is credited there and debited in the new session). Repeatable.
    /// </summary>
    public async Task<CarryForwardResult> CarryForwardAsync(CarryForwardRequest req, CancellationToken ct)
    {
        access.Require(P.FeesConfigure);
        var from = await db.AcademicSessions.FirstOrDefaultAsync(s => s.Id == req.FromSessionId, ct) ?? throw new NotFoundException("Session");
        var to = await db.AcademicSessions.FirstOrDefaultAsync(s => s.Id == req.ToSessionId, ct) ?? throw new NotFoundException("Session");
        if (to.StartDate <= from.StartDate) throw new BusinessRuleException("Dues can only be carried into a later session.");
        if (to.IsLocked) throw new BusinessRuleException($"{to.Name} is locked.");
        int students = 0; decimal total = 0;
        await InTxAsync(async () =>
        {
            students = 0; total = 0;
            var head = await db.FeeCategories.FirstOrDefaultAsync(c => c.Code == FeeSetupService.CarryForwardCode, ct);
            if (head is null)
            {
                head = new FeeCategory { Code = FeeSetupService.CarryForwardCode, Name = "Previous dues", DisplayOrder = 0 };
                db.FeeCategories.Add(head);
            }
            var inNext = db.StudentEnrollments.Where(e => e.AcademicSessionId == to.Id).Select(e => e.StudentId);
            var open = await db.FeeDemands.Where(d => d.AcademicSessionId == from.Id && DemandEngine.Open.Contains(d.Status) && inNext.Contains(d.StudentId)).ToListAsync(ct);
            foreach (var g in open.GroupBy(d => d.StudentId))
            {
                var amount = g.Sum(d => d.Outstanding);
                if (amount <= 0) continue;
                var firstDue = await db.FeeInstallments.Where(i => db.StudentFeeAssignments.Any(a => a.StudentId == g.Key && a.AcademicSessionId == to.Id && a.IsActive && a.FeeStructureId == i.FeeStructureId))
                    .OrderBy(i => i.DueDate).Select(i => (DateOnly?)i.DueDate).FirstOrDefaultAsync(ct) ?? to.StartDate;
                var demand = new FeeDemand
                {
                    StudentId = g.Key, AcademicSessionId = to.Id, FeeCategoryId = head.Id, GrossAmount = amount, DueDate = firstDue, IsCarryForward = true,
                    Description = $"Previous dues · {from.Name}", Status = DemandStatus.Unpaid
                };
                db.FeeDemands.Add(demand);
                foreach (var d in g) { d.Status = DemandStatus.CarriedForward; d.CarriedForwardToDemandId = demand.Id; }
                posting.Credit(g.Key, from.Id, LedgerEntryType.Adjustment, amount, nameof(FeeDemand), demand.Id, $"Carried forward to {to.Name}");
                posting.Debit(g.Key, to.Id, LedgerEntryType.OpeningBalance, amount, nameof(FeeDemand), demand.Id, $"Previous dues brought forward from {from.Name}");
                students++; total += amount;
            }
            posting.Audit("DUES_CARRIED_FORWARD", nameof(AcademicSession), to.Id, new { from = from.Name }, new { students, total });
            return true;
        }, ct);
        return new CarryForwardResult(students, total);
    }
}
