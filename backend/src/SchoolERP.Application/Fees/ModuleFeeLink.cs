using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

/// <summary>
/// How other modules touch a student's fee account: library fines become one-off dues, a transport assignment switches the
/// transport head on. Callers check their own permission (library.manage, transport.manage); every change goes through
/// the same ledger and audit log as the fee office. Callers save.
/// </summary>
public sealed class ModuleFeeLink(IAppDbContext db, FeePosting posting, DemandEngine engine)
{
    public const string LibraryFineCode = "LIBRARY_FINE";
    public const string TransportCode = "TRANSPORT";

    /// <summary>The fee head with this code, created (not optional, not refundable) if the school doesn't have it yet.</summary>
    public async Task<FeeCategory> HeadAsync(string code, string name, CancellationToken ct)
    {
        var head = await db.FeeCategories.FirstOrDefaultAsync(c => c.Code == code, ct);
        if (head is not null) return head;
        head = new FeeCategory { Code = code, Name = name, DisplayOrder = 90 };
        db.FeeCategories.Add(head);
        return head;
    }

    /// <summary>Adds a one-off due to the student's account in the current session. Returns the new demand.</summary>
    public async Task<FeeDemand> ChargeAsync(Guid studentId, FeeCategory head, decimal amount, DateOnly dueDate, string description, string audit, CancellationToken ct)
    {
        if (amount <= 0) throw new BusinessRuleException("The amount must be more than zero.");
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct)
                      ?? throw new BusinessRuleException("Set a current academic session first.");
        var d = new FeeDemand
        {
            StudentId = studentId, AcademicSessionId = session, FeeCategoryId = head.Id, GrossAmount = Math.Round(amount, 2), DueDate = dueDate,
            Description = $"{head.Name} · {description}", Status = DemandStatus.Unpaid
        };
        db.FeeDemands.Add(d);
        posting.Debit(studentId, session, LedgerEntryType.Demand, d.GrossAmount, nameof(FeeDemand), d.Id, d.Description);
        posting.Audit(audit, nameof(FeeDemand), d.Id, null, new { studentId, head = head.Code, amount = d.GrossAmount, description });
        return d;
    }

    /// <summary>Cancels a module charge that is still unpaid (e.g. a fine waived later). False if money was already paid on it.</summary>
    public async Task<bool> CancelChargeAsync(Guid demandId, string why, CancellationToken ct)
    {
        var d = await db.FeeDemands.FirstOrDefaultAsync(x => x.Id == demandId, ct);
        if (d is null || DemandEngine.Closed.Contains(d.Status) || d.Status == DemandStatus.Waived) return true;
        if (d.PaidAmount != 0) return false;
        engine.Cancel(d, why);
        posting.Audit("MODULE_CHARGE_CANCELLED", nameof(FeeDemand), d.Id, null, new { why });
        return true;
    }

    /// <summary>
    /// Opts a student in or out of an optional head for a session and recalculates their dues.
    /// No-op (false) when the student isn't on a fee structure that has this head as optional.
    /// </summary>
    public async Task<bool> SetOptionalHeadAsync(Guid studentId, Guid sessionId, Guid headId, bool on, CancellationToken ct)
    {
        var a = await db.StudentFeeAssignments.FirstOrDefaultAsync(x => x.StudentId == studentId && x.AcademicSessionId == sessionId && x.IsActive, ct);
        if (a is null) return false;
        var optional = await db.FeeStructureItems.AnyAsync(i => i.FeeStructureId == a.FeeStructureId && i.FeeCategoryId == headId && (i.IsOptional || i.FeeCategory.IsOptional), ct);
        if (!optional) return false;
        var ids = DemandEngine.OptionalIds(a.OptionalCategoryIdsJson);
        if (on ? !ids.Add(headId) : !ids.Remove(headId))
        {
            await engine.RecalculateAsync(studentId, sessionId, ct);   // amounts may still change (stop or dates)
            return true;
        }
        a.OptionalCategoryIdsJson = System.Text.Json.JsonSerializer.Serialize(ids);
        await db.SaveChangesAsync(ct);
        var o = await engine.RecalculateAsync(studentId, sessionId, ct);
        if (o.Locked > 0 && !on) throw new BusinessRuleException("Transport fees already paid can't be removed. Refund them from the fee account first, or set an end date instead.");
        return true;
    }

    /// <summary>Recalculates a student's dues (after a transport stop or date change).</summary>
    public Task<DemandEngine.Outcome> RecalculateAsync(Guid studentId, Guid sessionId, CancellationToken ct) => engine.RecalculateAsync(studentId, sessionId, ct);
}
