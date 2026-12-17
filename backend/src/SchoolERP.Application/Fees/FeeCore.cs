using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

using P = PermissionCatalog.Codes;

/// <summary>
/// Who may see a student's fees: the fee office (collect, configure, concession or finance reports) sees every student;
/// anyone else with fees.read only their own record or their linked children. Teachers never see fees.
/// </summary>
public sealed class FeeAccess(IAppDbContext db, ICurrentUser caller)
{
    public bool IsOffice => caller.HasPermission(P.FeesCollect) || caller.HasPermission(P.FeesConfigure) || caller.HasPermission(P.FeesConcession)
                            || caller.HasPermission(P.FinanceReports) || caller.HasPermission(P.FeesRefundApprove);

    public Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    public async Task<bool> CanSeeAsync(Guid studentId, CancellationToken ct)
    {
        if (IsOffice) return true;
        if (!caller.HasPermission(P.FeesRead)) return false;
        var uid = UserId;
        return await db.Students.AnyAsync(s => s.Id == studentId && s.UserId == uid, ct)
               || await db.ParentStudentMappings.AnyAsync(m => m.StudentId == studentId && m.Parent.UserId == uid, ct);
    }

    public async Task EnsureCanSeeAsync(Guid studentId, CancellationToken ct)
    {
        if (!await db.Students.AnyAsync(s => s.Id == studentId, ct)) throw new NotFoundException("Student");
        if (!await CanSeeAsync(studentId, ct)) throw new ForbiddenException("You can only see fees for your own children.");
    }

    public void Require(string permission, string? message = null)
    {
        if (!caller.HasPermission(permission)) throw new ForbiddenException(message ?? "You do not have permission to do this.");
    }

    public bool Has(string permission) => caller.HasPermission(permission);
}

public sealed class FeeSettingsService(IAppDbContext db)
{
    public const string Key = "fees";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<FeeSettings> GetAsync(CancellationToken ct)
    {
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return row is null ? FeeSettings.Default : JsonSerializer.Deserialize<FeeSettings>(row.Value, Json) ?? FeeSettings.Default;
    }

    public async Task<FeeSettings> SaveAsync(FeeSettings s, CancellationToken ct)
    {
        s = s with { ReceiptPrefix = s.ReceiptPrefix.Trim().ToUpperInvariant() };
        var json = JsonSerializer.Serialize(s, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json });
        else row.Value = json;
        await db.SaveChangesAsync(ct);
        return s;
    }
}

/// <summary>Writes the append-only student ledger and the fee audit log. Adds to the change tracker only; the caller saves.</summary>
public sealed class FeePosting(IAppDbContext db, ICurrentUser caller, IClock clock)
{
    public void Debit(Guid studentId, Guid sessionId, LedgerEntryType type, decimal amount, string refType, Guid refId, string narration, Guid? reversalOf = null) =>
        Post(studentId, sessionId, type, amount, 0, refType, refId, narration, reversalOf);

    public void Credit(Guid studentId, Guid sessionId, LedgerEntryType type, decimal amount, string refType, Guid refId, string narration, Guid? reversalOf = null) =>
        Post(studentId, sessionId, type, 0, amount, refType, refId, narration, reversalOf);

    /// <summary>Posts a signed change: positive is a debit (more due), negative a credit.</summary>
    public void Delta(Guid studentId, Guid sessionId, LedgerEntryType type, decimal delta, string refType, Guid refId, string narration)
    {
        if (delta > 0) Debit(studentId, sessionId, type, delta, refType, refId, narration);
        else if (delta < 0) Credit(studentId, sessionId, type, -delta, refType, refId, narration);
    }

    private void Post(Guid studentId, Guid sessionId, LedgerEntryType type, decimal debit, decimal credit, string refType, Guid refId, string narration, Guid? reversalOf)
    {
        if (debit == 0 && credit == 0) return;
        db.StudentFeeLedgers.Add(new StudentFeeLedger
        {
            StudentId = studentId, AcademicSessionId = sessionId, EntryDate = clock.UtcNow, EntryType = type, Debit = debit, Credit = credit,
            ReferenceType = refType, ReferenceId = refId, Narration = narration.Length > 300 ? narration[..300] : narration, ReversalOfEntryId = reversalOf
        });
    }

    public void Audit(string action, string entityType, Guid entityId, object? before, object? after) =>
        db.FeeAuditLogs.Add(new FeeAuditLog
        {
            Action = action, EntityType = entityType, EntityId = entityId, PerformedBy = caller.UserId ?? Guid.Empty,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before), AfterJson = after is null ? null : JsonSerializer.Serialize(after),
            IpAddress = caller.IpAddress
        });
}

/// <summary>
/// Creates and keeps a student's demands in step with their fee structure, optional heads and concessions.
/// Safe to run repeatedly: only differences are written, each difference is posted to the ledger, and a demand is
/// never revised below what has already been paid on it (such demands are reported as locked).
/// </summary>
public sealed class DemandEngine(IAppDbContext db, FeePosting posting, AttendanceCalendar calendar)
{
    public static readonly DemandStatus[] Open = [DemandStatus.Unpaid, DemandStatus.PartiallyPaid];
    public static readonly DemandStatus[] Closed = [DemandStatus.Cancelled, DemandStatus.CarriedForward];

    public sealed record Outcome(int Created, int Updated, int Unchanged, int Locked);

    public async Task<Outcome> RecalculateAsync(Guid studentId, Guid sessionId, CancellationToken ct)
    {
        var assignment = await db.StudentFeeAssignments.FirstOrDefaultAsync(a => a.StudentId == studentId && a.AcademicSessionId == sessionId && a.IsActive, ct);
        var existing = await db.FeeDemands.Where(d => d.StudentId == studentId && d.AcademicSessionId == sessionId && d.FeeInstallmentId != null).ToListAsync(ct);

        var desired = new List<(Guid InstallmentId, string InstallmentName, int Seq, DateOnly Due, Guid HeadId, string HeadName, decimal Gross)>();
        if (assignment is not null)
        {
            var structure = await db.FeeStructures.AsNoTracking().Include(s => s.Items).ThenInclude(i => i.FeeCategory)
                .FirstAsync(s => s.Id == assignment.FeeStructureId, ct);
            var installments = await db.FeeInstallments.AsNoTracking().Where(i => i.FeeStructureId == structure.Id).OrderBy(i => i.Sequence).ToListAsync(ct);
            var opted = OptionalIds(assignment.OptionalCategoryIdsJson);
            var shares = installments.Select(i => i.SharePercent).ToList();
            // Transport charged by stop: months the student actually uses transport, at their stop's fee (Phase 13).
            var transport = await Transport.TransportFees.PlanAsync(db, studentId, sessionId, installments.Select(i => i.DueDate).ToList(), ct);
            foreach (var item in structure.Items.OrderBy(i => i.FeeCategory.DisplayOrder))
            {
                if ((item.IsOptional || item.FeeCategory.IsOptional) && !opted.Contains(item.FeeCategoryId)) continue;
                var parts = transport is { } t && t.HeadId == item.FeeCategoryId ? t.PerInstallment : FeeMath.HeadPerInstallment(item.Amount, item.Frequency, shares);
                for (var i = 0; i < installments.Count; i++)
                    if (parts[i] > 0) desired.Add((installments[i].Id, installments[i].Name, installments[i].Sequence, installments[i].DueDate, item.FeeCategoryId, item.FeeCategory.Name, parts[i]));
            }
        }

        var concessions = await db.FeeConcessions.AsNoTracking().Where(c => c.StudentId == studentId && c.AcademicSessionId == sessionId && c.IsActive)
            .Select(c => new FeeMath.ConcessionTerm(c.FeeCategoryId, c.Type, c.Value)).ToListAsync(ct);
        var keyOf = (Guid inst, Guid head) => (inst, head);
        var lineIds = desired.ToDictionary(d => keyOf(d.InstallmentId, d.HeadId), _ => Guid.NewGuid());
        var discounts = FeeMath.Discounts(desired.Select(d => new FeeMath.DemandLine(lineIds[keyOf(d.InstallmentId, d.HeadId)], d.HeadId, d.Gross)).ToList(), concessions);

        int created = 0, updated = 0, unchanged = 0, locked = 0;
        foreach (var d in desired)
        {
            var discount = discounts[lineIds[keyOf(d.InstallmentId, d.HeadId)]];
            var row = existing.FirstOrDefault(x => x.FeeInstallmentId == d.InstallmentId && x.FeeCategoryId == d.HeadId);
            var description = $"{d.HeadName} · {d.InstallmentName}";
            if (row is null)
            {
                row = new FeeDemand
                {
                    StudentId = studentId, AcademicSessionId = sessionId, FeeInstallmentId = d.InstallmentId, FeeCategoryId = d.HeadId,
                    GrossAmount = d.Gross, DiscountAmount = discount, DueDate = d.Due, Description = description
                };
                row.Status = FeeMath.StatusOf(row.NetAmount, 0, discount, DemandStatus.Unpaid);
                db.FeeDemands.Add(row);
                posting.Debit(studentId, sessionId, LedgerEntryType.Demand, d.Gross, nameof(FeeDemand), row.Id, description);
                posting.Credit(studentId, sessionId, LedgerEntryType.Concession, discount, nameof(FeeDemand), row.Id, $"Concession · {description}");
                created++;
                continue;
            }
            if (row.Status is DemandStatus.Cancelled)
            {
                // Charged again (e.g. optional head opted back in): reopen only if nothing was ever paid on it.
                if (row.PaidAmount != 0) { locked++; continue; }
                row.Status = DemandStatus.Unpaid;
                posting.Debit(studentId, sessionId, LedgerEntryType.Demand, row.NetAmount, nameof(FeeDemand), row.Id, $"Charged again · {description}");
            }
            if (Closed.Contains(row.Status) || row.Status == DemandStatus.Waived) { unchanged++; continue; }
            row.DueDate = d.Due;
            if (row.GrossAmount == d.Gross && row.DiscountAmount == discount) { unchanged++; continue; }
            if (d.Gross - discount + row.LateFeeAmount < row.PaidAmount) { locked++; continue; }
            posting.Delta(studentId, sessionId, LedgerEntryType.Adjustment, d.Gross - row.GrossAmount, nameof(FeeDemand), row.Id, $"Fee revised · {description}");
            posting.Delta(studentId, sessionId, LedgerEntryType.Concession, row.DiscountAmount - discount, nameof(FeeDemand), row.Id, $"Concession revised · {description}");
            row.GrossAmount = d.Gross;
            row.DiscountAmount = discount;
            row.Description = description;
            row.Status = FeeMath.StatusOf(row.NetAmount, row.PaidAmount, row.DiscountAmount, DemandStatus.Unpaid);
            updated++;
        }

        // Demands no longer charged (head removed, optional head dropped, structure changed): cancel if untouched.
        foreach (var row in existing.Where(x => !desired.Any(d => d.InstallmentId == x.FeeInstallmentId && d.HeadId == x.FeeCategoryId)))
        {
            if (Closed.Contains(row.Status) || row.Status == DemandStatus.Waived) continue;
            if (row.PaidAmount != 0) { locked++; continue; }
            Cancel(row, "No longer charged");
            updated++;
        }
        return new Outcome(created, updated, unchanged, locked);
    }

    /// <summary>Cancels an unpaid demand and credits its balance to the ledger.</summary>
    public void Cancel(FeeDemand row, string why)
    {
        if (row.PaidAmount != 0) throw new BusinessRuleException("A demand with payments can't be cancelled. Refund the payment first.");
        posting.Credit(row.StudentId, row.AcademicSessionId, LedgerEntryType.Reversal, row.NetAmount, nameof(FeeDemand), row.Id, $"Cancelled ({why}) · {row.Description}");
        row.Status = DemandStatus.Cancelled;
    }

    /// <summary>Waives part or all of a demand's balance (late fee first), recorded as an immutable adjustment and a ledger credit.</summary>
    public void Waive(FeeDemand d, decimal amount, string reason, Guid approvedBy)
    {
        if (!Open.Contains(d.Status)) throw new BusinessRuleException("Nothing is outstanding on this due.");
        if (amount <= 0 || amount > d.Outstanding) throw new BusinessRuleException($"Only ₹{d.Outstanding:0.##} is outstanding on {d.Description}.");
        var lateUnpaid = Math.Max(0, d.LateFeeAmount - Math.Max(0, d.PaidAmount - (d.GrossAmount - d.DiscountAmount)));
        var fromLate = Math.Min(amount, lateUnpaid);
        d.LateFeeAmount -= fromLate;
        d.DiscountAmount += amount - fromLate;
        var adj = new FeeAdjustment { StudentId = d.StudentId, FeeDemandId = d.Id, Amount = -amount, Reason = reason, ApprovedBy = approvedBy };
        db.FeeAdjustments.Add(adj);
        posting.Credit(d.StudentId, d.AcademicSessionId, LedgerEntryType.Adjustment, amount, nameof(FeeAdjustment), adj.Id, $"Waived · {d.Description} ({reason})");
        posting.Audit("DUE_WAIVED", nameof(FeeDemand), d.Id, null, new { amount, reason });
        d.Status = d.Outstanding == 0 ? DemandStatus.Waived : FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status);
    }

    public static HashSet<Guid> OptionalIds(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : (JsonSerializer.Deserialize<List<Guid>>(json) ?? []).ToHashSet();

    /// <summary>
    /// Brings late fees up to date (one student, or the whole school). A late fee is charged once per student and
    /// installment, on the installment's total (not per fee head): it is held on one open demand of that installment.
    /// Only the change is posted, so it is safe to run many times a day. Exempt installments go back to no late fee,
    /// never below what has already been paid.
    /// </summary>
    public async Task<int> ApplyLateFeesAsync(Guid? studentId, CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var overdueKeys = db.FeeDemands.Where(d => Open.Contains(d.Status) && d.FeeInstallmentId != null && d.DueDate < today && (studentId == null || d.StudentId == studentId))
            .Select(d => new { d.StudentId, d.FeeInstallmentId });
        var demands = await db.FeeDemands.Where(d => d.FeeInstallmentId != null && !Closed.Contains(d.Status)
            && overdueKeys.Any(k => k.StudentId == d.StudentId && k.FeeInstallmentId == d.FeeInstallmentId)).ToListAsync(ct);
        if (demands.Count == 0) return 0;

        var instIds = demands.Select(d => d.FeeInstallmentId!.Value).Distinct().ToList();
        var installments = await db.FeeInstallments.AsNoTracking().Where(i => instIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var ruleIds = installments.Values.Where(i => i.LateFeeRuleId != null).Select(i => i.LateFeeRuleId!.Value).Distinct().ToList();
        var rules = await db.LateFeeRules.AsNoTracking().Where(r => ruleIds.Contains(r.Id) && r.IsActive).ToDictionaryAsync(r => r.Id, ct);
        var studentIds = demands.Select(d => d.StudentId).Distinct().ToList();
        var exemptions = await db.LateFeeExemptions.AsNoTracking().Where(e => studentIds.Contains(e.StudentId)).ToListAsync(ct);

        var changed = 0;
        foreach (var g in demands.GroupBy(d => (d.StudentId, Inst: d.FeeInstallmentId!.Value)))
        {
            var inst = installments[g.Key.Inst];
            var rows = g.ToList();
            var exempt = exemptions.Any(e => e.StudentId == g.Key.StudentId && (e.FeeDemandId == null || rows.Any(r => r.Id == e.FeeDemandId)));
            var netBefore = rows.Sum(r => r.GrossAmount - r.DiscountAmount);
            var principalPaid = rows.Sum(r => Math.Min(r.PaidAmount, r.GrossAmount - r.DiscountAmount));
            if (!exempt && netBefore - principalPaid <= 0) continue;   // fee itself paid: the late fee stays as it is until paid
            decimal target = 0;
            if (!exempt && inst.LateFeeRuleId is { } rid && rules.TryGetValue(rid, out var rule))
            {
                var grace = inst.GracePeriodDays > 0 ? inst.GracePeriodDays : rule.GracePeriodDays;
                target = FeeMath.LateFee(rule.Type, rule.Value, rule.MaximumAmount, grace, rows.Min(r => r.DueDate), netBefore, netBefore - principalPaid, today);
            }
            var current = rows.Sum(r => r.LateFeeAmount);
            if (target == current) continue;

            if (target > current)
            {
                // Put the increase on the open demand with the most left to pay (it stays open until the late fee is paid too).
                var carrier = rows.Where(r => Open.Contains(r.Status)).OrderByDescending(r => r.LateFeeAmount > 0).ThenByDescending(r => r.Outstanding).FirstOrDefault();
                if (carrier is null) continue;
                Change(carrier, target - current);
            }
            else
            {
                // Reduce, never below what has been paid on a demand beyond its fee.
                var cut = current - target;
                foreach (var r in rows.Where(r => r.LateFeeAmount > 0).OrderByDescending(r => r.LateFeeAmount))
                {
                    var floor = Math.Max(0, r.PaidAmount - (r.GrossAmount - r.DiscountAmount));
                    var take = Math.Min(cut, r.LateFeeAmount - floor);
                    if (take <= 0) continue;
                    Change(r, -take);
                    cut -= take;
                    if (cut == 0) break;
                }
            }
            changed++;
        }
        return changed;

        void Change(FeeDemand d, decimal delta)
        {
            posting.Delta(d.StudentId, d.AcademicSessionId, LedgerEntryType.LateFee, delta, nameof(FeeDemand), d.Id,
                delta > 0 ? $"Late fee · {d.Description}" : $"Late fee reduced · {d.Description}");
            d.LateFeeAmount += delta;
            d.Status = FeeMath.StatusOf(d.NetAmount, d.PaidAmount, d.DiscountAmount, d.Status == DemandStatus.Paid ? DemandStatus.Unpaid : d.Status);
        }
    }

    /// <summary>The structure that applies to a student: their section's own structure, else the class structure.</summary>
    public async Task<FeeStructure?> EffectiveStructureAsync(Guid sessionId, Guid classId, Guid sectionId, CancellationToken ct) =>
        await db.FeeStructures.Where(s => s.AcademicSessionId == sessionId && s.ClassId == classId && s.IsActive && s.SectionId == sectionId).FirstOrDefaultAsync(ct)
        ?? await db.FeeStructures.Where(s => s.AcademicSessionId == sessionId && s.ClassId == classId && s.IsActive && s.SectionId == null).FirstOrDefaultAsync(ct);
}
