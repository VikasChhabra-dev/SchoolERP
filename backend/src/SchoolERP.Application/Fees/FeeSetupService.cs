using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

/// <summary>Fee heads, late-fee rules, discount templates, settings and fee structures (with installments). Writes need fees.configure.</summary>
public sealed class FeeSetupService(IAppDbContext db, FeeSettingsService settings, DemandEngine engine,
    IValidator<SaveFeeHeadRequest> headValidator, IValidator<SaveLateFeeRuleRequest> ruleValidator, IValidator<SaveDiscountRequest> discountValidator,
    IValidator<SaveStructureRequest> structureValidator, IValidator<FeeSettings> settingsValidator)
{
    // ---------------- Settings ----------------

    public Task<FeeSettings> GetSettingsAsync(CancellationToken ct) => settings.GetAsync(ct);

    public async Task<FeeSettings> SaveSettingsAsync(FeeSettings s, CancellationToken ct)
    {
        await settingsValidator.ValidateAndThrowAsync(s, ct);
        return await settings.SaveAsync(s, ct);
    }

    // ---------------- Heads ----------------

    public async Task<IReadOnlyList<FeeHeadView>> HeadsAsync(CancellationToken ct)
    {
        var used = await db.FeeDemands.Select(d => d.FeeCategoryId).Distinct().Union(db.FeeStructureItems.Select(i => i.FeeCategoryId).Distinct()).ToListAsync(ct);
        return await db.FeeCategories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name)
            .Select(c => new FeeHeadView(c.Id, c.Code, c.Name, c.IsRefundable, c.IsOptional, c.DisplayOrder, used.Contains(c.Id))).ToListAsync(ct);
    }

    public async Task<FeeHeadView> SaveHeadAsync(Guid? id, SaveFeeHeadRequest req, CancellationToken ct)
    {
        await headValidator.ValidateAndThrowAsync(req, ct);
        var code = req.Code.Trim().ToUpperInvariant();
        if (code == CarryForwardCode && (id is null || !await db.FeeCategories.AnyAsync(c => c.Id == id && c.Code == code, ct)))
            throw new ConflictException($"{CarryForwardCode} is reserved for dues carried forward.");
        if (await db.FeeCategories.AnyAsync(c => c.Code == code && c.Id != id, ct)) throw new ConflictException($"A fee head with code {code} already exists.");
        var c = id is null ? new FeeCategory() : await db.FeeCategories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee head");
        if (id is null) db.FeeCategories.Add(c);
        c.Code = code; c.Name = req.Name.Trim(); c.IsRefundable = req.IsRefundable; c.IsOptional = req.IsOptional; c.DisplayOrder = req.DisplayOrder;
        await db.SaveChangesAsync(ct);
        return (await HeadsAsync(ct)).First(h => h.Id == c.Id);
    }

    public async Task DeleteHeadAsync(Guid id, CancellationToken ct)
    {
        var c = await db.FeeCategories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee head");
        if (await db.FeeDemands.AnyAsync(d => d.FeeCategoryId == id, ct) || await db.FeeStructureItems.AnyAsync(i => i.FeeCategoryId == id, ct))
            throw new BusinessRuleException("This fee head is used in a fee structure or on students' dues and can't be deleted.");
        db.FeeCategories.Remove(c);   // soft delete
        await db.SaveChangesAsync(ct);
    }

    public const string CarryForwardCode = "PREV_DUES";

    // ---------------- Late-fee rules ----------------

    public static string Describe(LateFeeType t, decimal v, int grace, decimal? max) =>
        (t switch { LateFeeType.Fixed => $"₹{v:0.##} once", LateFeeType.Percentage => $"{v:0.##}% of the installment", _ => $"₹{v:0.##} a day" })
        + (grace > 0 ? $" after {grace} day{(grace == 1 ? "" : "s")} grace" : "") + (max is { } m ? $", up to ₹{m:0.##}" : "");

    public async Task<IReadOnlyList<LateFeeRuleView>> RulesAsync(CancellationToken ct) =>
        (await db.LateFeeRules.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct))
        .Select(r => new LateFeeRuleView(r.Id, r.Name, r.Type, r.Value, r.GracePeriodDays, r.MaximumAmount, r.IsActive, Describe(r.Type, r.Value, r.GracePeriodDays, r.MaximumAmount))).ToList();

    public async Task<LateFeeRuleView> SaveRuleAsync(Guid? id, SaveLateFeeRuleRequest req, CancellationToken ct)
    {
        await ruleValidator.ValidateAndThrowAsync(req, ct);
        var r = id is null ? new LateFeeRule() : await db.LateFeeRules.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Late-fee rule");
        if (id is null) db.LateFeeRules.Add(r);
        r.Name = req.Name.Trim(); r.Type = req.Type; r.Value = req.Value; r.GracePeriodDays = req.GracePeriodDays; r.MaximumAmount = req.MaximumAmount; r.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return (await RulesAsync(ct)).First(x => x.Id == r.Id);
    }

    public async Task DeleteRuleAsync(Guid id, CancellationToken ct)
    {
        var r = await db.LateFeeRules.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Late-fee rule");
        if (await db.FeeInstallments.AnyAsync(i => i.LateFeeRuleId == id, ct))
            throw new BusinessRuleException("This rule is used by installments. Switch it off instead, or remove it from those installments first.");
        db.LateFeeRules.Remove(r);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Discount templates ----------------

    public async Task<IReadOnlyList<DiscountView>> DiscountsAsync(CancellationToken ct)
    {
        var heads = await db.FeeCategories.AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        return (await db.FeeDiscounts.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct)).Select(d =>
        {
            var head = HeadOf(d.ApplicableCategoryIdsJson);
            return new DiscountView(d.Id, d.Name, d.Kind, d.Type, d.Value, head, head is { } h && heads.TryGetValue(h, out var n) ? n : null, d.IsActive);
        }).ToList();
    }

    public static Guid? HeadOf(string? json) => DemandEngine.OptionalIds(json).Cast<Guid?>().FirstOrDefault();

    public async Task<DiscountView> SaveDiscountAsync(Guid? id, SaveDiscountRequest req, CancellationToken ct)
    {
        await discountValidator.ValidateAndThrowAsync(req, ct);
        if (req.HeadId is { } h && !await db.FeeCategories.AnyAsync(c => c.Id == h, ct)) throw new NotFoundException("Fee head");
        var d = id is null ? new FeeDiscount() : await db.FeeDiscounts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Discount");
        if (id is null) db.FeeDiscounts.Add(d);
        d.Name = req.Name.Trim(); d.Kind = req.Kind; d.Type = req.Type; d.Value = req.Value; d.IsActive = req.IsActive;
        d.ApplicableCategoryIdsJson = req.HeadId is { } hid ? System.Text.Json.JsonSerializer.Serialize(new[] { hid }) : null;
        await db.SaveChangesAsync(ct);
        return (await DiscountsAsync(ct)).First(x => x.Id == d.Id);
    }

    public async Task DeleteDiscountAsync(Guid id, CancellationToken ct)
    {
        var d = await db.FeeDiscounts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Discount");
        db.FeeDiscounts.Remove(d);   // soft delete; concessions already granted keep their own terms
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Structures ----------------

    public async Task<IReadOnlyList<StructureListItem>> StructuresAsync(Guid? sessionId, CancellationToken ct)
    {
        var sid = sessionId ?? await CurrentSessionIdAsync(ct);
        var list = await db.FeeStructures.AsNoTracking().Where(s => s.AcademicSessionId == sid)
            .Select(s => new
            {
                s.Id, s.Name, s.AcademicSessionId, s.ClassId, ClassName = db.Classes.Where(c => c.Id == s.ClassId).Select(c => c.Name).First(),
                Order = db.Classes.Where(c => c.Id == s.ClassId).Select(c => c.DisplayOrder).First(), s.SectionId,
                SectionName = db.Sections.Where(x => x.Id == s.SectionId).Select(x => x.Name).FirstOrDefault(), s.IsActive,
                Items = s.Items.Select(i => new { i.Amount, i.Frequency, Optional = i.IsOptional || i.FeeCategory.IsOptional }).ToList(),
                Installments = db.FeeInstallments.Count(i => i.FeeStructureId == s.Id),
                Students = db.StudentFeeAssignments.Count(a => a.FeeStructureId == s.Id && a.IsActive),
                WithDemands = db.StudentFeeAssignments.Count(a => a.FeeStructureId == s.Id && a.IsActive &&
                    db.FeeDemands.Any(d => d.StudentId == a.StudentId && d.AcademicSessionId == s.AcademicSessionId && d.FeeInstallmentId != null))
            }).ToListAsync(ct);
        return list.OrderBy(x => x.Order).ThenBy(x => x.SectionName)
            .Select(x => new StructureListItem(x.Id, x.Name, x.AcademicSessionId, x.ClassId, x.ClassName, x.SectionId, x.SectionName,
                x.Items.Where(i => !i.Optional).Sum(i => FeeMath.AnnualAmount(i.Amount, i.Frequency)), x.Installments, x.Students, x.WithDemands, x.IsActive)).ToList();
    }

    public async Task<StructureDetail> StructureAsync(Guid id, CancellationToken ct)
    {
        var s = await db.FeeStructures.AsNoTracking().Include(x => x.Items).ThenInclude(i => i.FeeCategory).Include(x => x.AcademicSession)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee structure");
        var cls = await db.Classes.AsNoTracking().Where(c => c.Id == s.ClassId).Select(c => c.Name).FirstAsync(ct);
        var section = s.SectionId is null ? null : await db.Sections.AsNoTracking().Where(x => x.Id == s.SectionId).Select(x => x.Name).FirstOrDefaultAsync(ct);
        var inst = await db.FeeInstallments.AsNoTracking().Where(i => i.FeeStructureId == id).OrderBy(i => i.Sequence).ToListAsync(ct);
        var instIds = inst.Select(i => i.Id).ToList();
        var withDemands = await db.FeeDemands.Where(d => d.FeeInstallmentId != null && instIds.Contains(d.FeeInstallmentId.Value) && d.Status != DemandStatus.Cancelled)
            .Select(d => d.FeeInstallmentId!.Value).Distinct().ToListAsync(ct);
        var rules = await db.LateFeeRules.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var shares = inst.Select(i => i.SharePercent).ToList();
        var items = s.Items.OrderBy(i => i.FeeCategory.DisplayOrder).ToList();
        var mandatory = items.Where(i => !i.IsOptional && !i.FeeCategory.IsOptional).ToList();
        var perInst = new decimal[inst.Count];
        foreach (var it in mandatory)
        {
            var parts = FeeMath.HeadPerInstallment(it.Amount, it.Frequency, shares);
            for (var k = 0; k < inst.Count; k++) perInst[k] += parts[k];
        }
        return new StructureDetail(s.Id, s.Name, s.AcademicSessionId, s.AcademicSession.Name, s.ClassId, cls, s.SectionId, section,
            items.Select(i => new StructureItemView(i.FeeCategoryId, i.FeeCategory.Name, i.IsOptional || i.FeeCategory.IsOptional, i.Amount, i.Frequency, FeeMath.AnnualAmount(i.Amount, i.Frequency))).ToList(),
            inst.Select((i, k) => new InstallmentView(i.Id, i.Name, i.Sequence, i.DueDate, i.GracePeriodDays, i.SharePercent, i.LateFeeRuleId,
                i.LateFeeRuleId is { } r && rules.TryGetValue(r, out var rn) ? rn : null, perInst[k], withDemands.Contains(i.Id))).ToList(),
            mandatory.Sum(i => FeeMath.AnnualAmount(i.Amount, i.Frequency)), items.Sum(i => FeeMath.AnnualAmount(i.Amount, i.Frequency)),
            await db.StudentFeeAssignments.CountAsync(a => a.FeeStructureId == id && a.IsActive, ct), s.IsActive);
    }

    public async Task<StructureDetail> SaveStructureAsync(Guid? id, SaveStructureRequest req, CancellationToken ct)
    {
        await structureValidator.ValidateAndThrowAsync(req, ct);
        var session = await db.AcademicSessions.FirstOrDefaultAsync(s => s.Id == req.AcademicSessionId, ct) ?? throw new NotFoundException("Session");
        if (session.IsLocked) throw new BusinessRuleException("This session is locked.");
        if (!await db.Classes.AnyAsync(c => c.Id == req.ClassId, ct)) throw new NotFoundException("Class");
        if (req.SectionId is { } secId && !await db.Sections.AnyAsync(s => s.Id == secId && s.ClassId == req.ClassId && s.AcademicSessionId == session.Id, ct))
            throw new BusinessRuleException("The section doesn't belong to this class in that session.");
        var headIds = req.Items.Select(i => i.HeadId).ToList();
        var heads = await db.FeeCategories.Where(c => headIds.Contains(c.Id)).ToListAsync(ct);
        if (heads.Count != headIds.Count) throw new NotFoundException("Fee head");
        if (heads.Any(h => h.Code == CarryForwardCode)) throw new BusinessRuleException("Previous dues can't be part of a fee structure.");
        foreach (var i in req.Installments)
        {
            if (i.DueDate < session.StartDate || i.DueDate > session.EndDate) throw new BusinessRuleException($"{i.Name}: the due date must be within the session ({session.Name}).");
            if (i.LateFeeRuleId is { } r && !await db.LateFeeRules.AnyAsync(x => x.Id == r, ct)) throw new NotFoundException("Late-fee rule");
        }
        if (await db.FeeStructures.AnyAsync(s => s.Id != id && s.AcademicSessionId == session.Id && s.ClassId == req.ClassId && s.SectionId == req.SectionId && s.IsActive, ct))
            throw new ConflictException(req.SectionId is null ? "This class already has a fee structure for the session." : "This section already has its own fee structure.");

        FeeStructure s;
        if (id is null)
        {
            s = new FeeStructure { AcademicSessionId = session.Id, ClassId = req.ClassId, SectionId = req.SectionId };
            db.FeeStructures.Add(s);
        }
        else
        {
            s = await db.FeeStructures.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee structure");
            if (s.AcademicSessionId != req.AcademicSessionId || s.ClassId != req.ClassId || s.SectionId != req.SectionId)
            {
                if (await db.StudentFeeAssignments.AnyAsync(a => a.FeeStructureId == s.Id, ct))
                    throw new BusinessRuleException("Students are already on this structure; its class, section and session can't change. Create a new structure instead.");
                s.AcademicSessionId = session.Id; s.ClassId = req.ClassId; s.SectionId = req.SectionId;
            }
        }
        s.Name = req.Name.Trim();

        // Items: replace (amount changes reach students when demands are regenerated).
        foreach (var old in s.Items.ToList()) db.FeeStructureItems.Remove(old);
        foreach (var it in req.Items)
            db.FeeStructureItems.Add(new FeeStructureItem { FeeStructureId = s.Id, FeeCategoryId = it.HeadId, Amount = it.Amount, Frequency = it.Frequency,
                IsOptional = heads.First(h => h.Id == it.HeadId).IsOptional });

        // Installments: update by id, add new, remove only those without demands.
        var existing = id is null ? [] : await db.FeeInstallments.Where(i => i.FeeStructureId == s.Id).ToListAsync(ct);
        var keep = req.Installments.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToHashSet();
        foreach (var gone in existing.Where(e => !keep.Contains(e.Id)))
        {
            if (await db.FeeDemands.AnyAsync(d => d.FeeInstallmentId == gone.Id && d.Status != DemandStatus.Cancelled, ct))
                throw new BusinessRuleException($"{gone.Name} already has students' dues and can't be removed.");
            db.FeeInstallments.Remove(gone);
        }
        var seq = 1;
        foreach (var dto in req.Installments.OrderBy(i => i.DueDate))
        {
            var row = dto.Id is { } iid ? existing.FirstOrDefault(e => e.Id == iid) ?? throw new NotFoundException("Installment") : null;
            if (row is null) db.FeeInstallments.Add(row = new FeeInstallment { FeeStructureId = s.Id });
            row.Name = dto.Name.Trim(); row.Sequence = seq++; row.DueDate = dto.DueDate; row.GracePeriodDays = dto.GracePeriodDays;
            row.SharePercent = dto.SharePercent; row.LateFeeRuleId = dto.LateFeeRuleId;
        }
        await db.SaveChangesAsync(ct);
        return await StructureAsync(s.Id, ct);
    }

    public async Task DeleteStructureAsync(Guid id, CancellationToken ct)
    {
        var s = await db.FeeStructures.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee structure");
        var instIds = await db.FeeInstallments.Where(i => i.FeeStructureId == id).Select(i => i.Id).ToListAsync(ct);
        if (await db.FeeDemands.AnyAsync(d => d.FeeInstallmentId != null && instIds.Contains(d.FeeInstallmentId.Value), ct))
            throw new BusinessRuleException("Dues have been generated from this structure. Switch it off instead of deleting it.");
        db.StudentFeeAssignments.RemoveRange(await db.StudentFeeAssignments.Where(a => a.FeeStructureId == id).ToListAsync(ct));
        db.FeeStructures.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Copies a structure to other classes (same session) or to the same class in another session (due dates move by whole years).</summary>
    public async Task<CopyResult> CopyStructureAsync(Guid id, CopyStructureRequest req, CancellationToken ct)
    {
        var src = await StructureAsync(id, ct);
        var targetSession = req.TargetSessionId is { } ts ? await db.AcademicSessions.FirstOrDefaultAsync(s => s.Id == ts, ct) ?? throw new NotFoundException("Session")
            : await db.AcademicSessions.FirstAsync(s => s.Id == src.AcademicSessionId, ct);
        var srcSession = await db.AcademicSessions.FirstAsync(s => s.Id == src.AcademicSessionId, ct);
        var years = targetSession.StartDate.Year - srcSession.StartDate.Year;
        var classIds = req.ClassIds.Count > 0 ? req.ClassIds : [src.ClassId];
        int created = 0; var skipped = new List<string>();
        foreach (var cid in classIds.Distinct())
        {
            var cname = await db.Classes.Where(c => c.Id == cid).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Class");
            if (cid == src.ClassId && targetSession.Id == src.AcademicSessionId) { skipped.Add($"{cname}: same as the original"); continue; }
            if (await db.FeeStructures.AnyAsync(s => s.AcademicSessionId == targetSession.Id && s.ClassId == cid && s.SectionId == null && s.IsActive, ct))
            { skipped.Add($"{cname}: already has a structure"); continue; }
            await SaveStructureAsync(null, new SaveStructureRequest(targetSession.Id, cid, null, src.Name.Replace(src.ClassName, cname),
                src.Items.Select(i => new StructureItemDto(i.HeadId, i.Amount, i.Frequency)).ToList(),
                src.Installments.Select(i => new InstallmentDto(null, i.Name, i.DueDate.AddYears(years), i.GracePeriodDays, i.SharePercent, i.LateFeeRuleId)).ToList()), ct);
            created++;
        }
        return new CopyResult(created, skipped);
    }

    public async Task<StructureDetail> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var s = await db.FeeStructures.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee structure");
        if (active && await db.FeeStructures.AnyAsync(x => x.Id != id && x.AcademicSessionId == s.AcademicSessionId && x.ClassId == s.ClassId && x.SectionId == s.SectionId && x.IsActive, ct))
            throw new ConflictException("Another structure is already active for this class and section.");
        s.IsActive = active;
        await db.SaveChangesAsync(ct);
        return await StructureAsync(id, ct);
    }

    /// <summary>
    /// Puts every current student of the class (or section) on the structure that applies to them and creates or updates
    /// their demands. Repeatable; demands with payments are only revised if the new amount still covers what was paid.
    /// </summary>
    public async Task<GenerateResult> GenerateAsync(Guid id, CancellationToken ct)
    {
        var s = await db.FeeStructures.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Fee structure");
        if (!s.IsActive) throw new BusinessRuleException("Switch the structure on before generating dues.");
        if (!await db.FeeInstallments.AnyAsync(i => i.FeeStructureId == id, ct)) throw new BusinessRuleException("Add installments first.");
        var session = await db.AcademicSessions.FirstAsync(x => x.Id == s.AcademicSessionId, ct);
        if (session.IsLocked) throw new BusinessRuleException("This session is locked.");

        var enrolled = await db.StudentEnrollments.Where(e => e.AcademicSessionId == s.AcademicSessionId && e.Section.ClassId == s.ClassId && e.IsCurrent
                && e.Student.Status == StudentStatus.Active && (s.SectionId == null || e.SectionId == s.SectionId))
            .Select(e => new { e.StudentId, e.SectionId }).ToListAsync(ct);
        var sectionStructures = s.SectionId is null
            ? await db.FeeStructures.Where(x => x.AcademicSessionId == s.AcademicSessionId && x.ClassId == s.ClassId && x.SectionId != null && x.IsActive)
                .Select(x => x.SectionId!.Value).ToListAsync(ct)
            : [];
        var notes = new List<string>();
        var targets = enrolled.Where(e => !sectionStructures.Contains(e.SectionId)).Select(e => e.StudentId).ToList();
        if (targets.Count < enrolled.Count) notes.Add($"{enrolled.Count - targets.Count} students are in sections with their own structure and were left out.");

        int created = 0, updated = 0, unchanged = 0, locked = 0;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            created = updated = unchanged = locked = 0;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var assignments = await db.StudentFeeAssignments.Where(a => a.AcademicSessionId == s.AcademicSessionId && targets.Contains(a.StudentId)).ToListAsync(ct);
            foreach (var sid in targets)
            {
                var mine = assignments.Where(a => a.StudentId == sid).ToList();
                var current = mine.FirstOrDefault(a => a.FeeStructureId == id);
                foreach (var other in mine.Where(a => a.FeeStructureId != id && a.IsActive)) other.IsActive = false;
                if (current is null) db.StudentFeeAssignments.Add(new StudentFeeAssignment { StudentId = sid, AcademicSessionId = s.AcademicSessionId, FeeStructureId = id });
                else current.IsActive = true;
            }
            await db.SaveChangesAsync(ct);
            foreach (var sid in targets)
            {
                var o = await engine.RecalculateAsync(sid, s.AcademicSessionId, ct);
                created += o.Created; updated += o.Updated; unchanged += o.Unchanged; locked += o.Locked;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        if (locked > 0) notes.Add($"{locked} dues already have payments larger than the new amount and were left as they are.");
        return new GenerateResult(targets.Count, created, updated, unchanged, locked, notes);
    }

    internal async Task<Guid> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("Set a current academic session first.");
}
