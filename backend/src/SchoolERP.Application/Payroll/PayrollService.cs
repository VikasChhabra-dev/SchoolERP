using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payroll;

using P = PermissionCatalog.Codes;

public interface IPayslipPdf
{
    byte[] Render(PayslipView slip, SchoolHeader school);
}

/// <summary>
/// Pure monthly pay arithmetic. Basic and earnings are paid for the days worked: (days employed in the month − loss-of-pay
/// days) ÷ days in the month. Percentage deductions (e.g. PF) apply to the basic actually earned; fixed deductions apply in
/// full when any day is payable. One-off adjustments are added as an earning (positive) or a deduction (negative).
/// </summary>
public static class PayrollMath
{
    public sealed record Result(decimal Basic, decimal Allowances, decimal Gross, decimal Deductions, decimal Net, decimal PayableDays, decimal LopAmount, IReadOnlyList<PayslipLine> Lines);

    public static decimal Full(SalaryComponent c, decimal basic) => c.PercentOfBasic ? Math.Round(basic * c.Value / 100m, 0, MidpointRounding.AwayFromZero) : c.Value;

    public static Result Compute(decimal basic, IReadOnlyList<SalaryComponent> components, int daysInMonth, int employedDays, decimal lopDays,
        IReadOnlyList<(string Label, decimal Amount)> adjustments)
    {
        var lop = Math.Min(lopDays, employedDays);
        var payable = Math.Max(0, employedDays - lop);
        var factor = daysInMonth == 0 ? 0 : payable / daysInMonth;
        static decimal R(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);
        var lines = new List<PayslipLine>();

        var earnedBasic = R(basic * factor);
        lines.Add(new PayslipLine("Basic", SalaryComponentKind.Earning, earnedBasic));
        decimal fullGross = basic, earned = earnedBasic;
        foreach (var c in components.Where(c => c.Kind == SalaryComponentKind.Earning))
        {
            var full = Full(c, basic);
            fullGross += full;
            var amt = R(full * factor);
            earned += amt;
            lines.Add(new PayslipLine(c.Name, SalaryComponentKind.Earning, amt));
        }
        foreach (var a in adjustments.Where(a => a.Amount > 0)) { earned += a.Amount; lines.Add(new PayslipLine(a.Label, SalaryComponentKind.Earning, a.Amount)); }

        decimal deductions = 0;
        foreach (var c in components.Where(c => c.Kind == SalaryComponentKind.Deduction))
        {
            var amt = payable == 0 ? 0 : c.PercentOfBasic ? R(earnedBasic * c.Value / 100m) : c.Value;
            deductions += amt;
            lines.Add(new PayslipLine(c.Name, SalaryComponentKind.Deduction, amt));
        }
        foreach (var a in adjustments.Where(a => a.Amount < 0)) { deductions += -a.Amount; lines.Add(new PayslipLine(a.Label, SalaryComponentKind.Deduction, -a.Amount)); }

        var lopAmount = daysInMonth == 0 ? 0 : R(fullGross * lop / daysInMonth);
        return new Result(earnedBasic, earned - earnedBasic, earned, deductions, earned - deductions, payable, lopAmount, lines);
    }
}

/// <summary>Salary structures (with history), the monthly payroll (preview → finalize → paid), corrections by reversal, payslips and the register.</summary>
public sealed class PayrollService(IAppDbContext db, ICurrentUser caller, AttendanceCalendar calendar, IClock clock, ISpreadsheet sheets, IPayslipPdf pdf,
    SchoolHeaderProvider headers, IValidator<SaveSalaryStructureRequest> structureValidator, IValidator<AddAdjustmentRequest> adjustmentValidator,
    IValidator<PaySalariesRequest> payValidator)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private void Require()
    {
        if (!caller.HasPermission(P.SalaryManage)) throw new ForbiddenException("Salaries need the salary permission.");
    }

    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    private sealed record Emp(Guid Id, EmployeeType Type, string Code, string Name, string? Designation, bool IsActive, DateOnly Joining, DateOnly? Relieving, Guid? UserId);

    private async Task<List<Emp>> EmployeesAsync(CancellationToken ct)
    {
        var t = await db.Teachers.AsNoTracking().Select(e => new Emp(e.Id, EmployeeType.Teacher, e.EmployeeCode, e.FullName, e.Designation, e.IsActive, e.JoiningDate, e.RelievingDate, e.UserId)).ToListAsync(ct);
        var s = await db.Staff.AsNoTracking().Select(e => new Emp(e.Id, EmployeeType.Staff, e.EmployeeCode, e.FullName, e.Designation, e.IsActive, e.JoiningDate, e.RelievingDate, e.UserId)).ToListAsync(ct);
        return t.Concat(s).OrderBy(e => e.Code).ToList();
    }

    private static IReadOnlyList<SalaryComponent> Components(string json) => JsonSerializer.Deserialize<List<SalaryComponent>>(json, Json) ?? [];

    private async Task<DateOnly?> LastFinalizedMonthAsync(CancellationToken ct)
    {
        var last = await db.PayrollRuns.OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).Select(r => new { r.Year, r.Month }).FirstOrDefaultAsync(ct);
        return last is null ? null : new DateOnly(last.Year, last.Month, 1);
    }

    private static SalaryStructureView View(EmployeeSalaryStructure s, DateOnly? lastFinalized)
    {
        var comps = Components(s.ComponentsJson);
        var gross = s.Basic + comps.Where(c => c.Kind == SalaryComponentKind.Earning).Sum(c => PayrollMath.Full(c, s.Basic));
        var ded = comps.Where(c => c.Kind == SalaryComponentKind.Deduction).Sum(c => PayrollMath.Full(c, s.Basic));
        return new SalaryStructureView(s.Id, s.EmployeeId, s.EmployeeType, s.EffectiveFrom, s.Basic, comps, gross, ded, gross - ded, s.Remarks,
            lastFinalized is null || s.EffectiveFrom > lastFinalized);
    }

    // ---------------- Structures ----------------

    public async Task<IReadOnlyList<EmployeePayRow>> EmployeesWithPayAsync(CancellationToken ct)
    {
        Require();
        var emps = await EmployeesAsync(ct);
        var all = await db.EmployeeSalaryStructures.AsNoTracking().ToListAsync(ct);
        var last = await LastFinalizedMonthAsync(ct);
        var today = await calendar.TodayAsync(ct);
        return emps.Select(e =>
        {
            var mine = all.Where(s => s.EmployeeId == e.Id && s.EmployeeType == e.Type).OrderByDescending(s => s.EffectiveFrom).ToList();
            var current = mine.FirstOrDefault(s => s.EffectiveFrom <= today) ?? mine.LastOrDefault();
            return new EmployeePayRow(e.Id, e.Type, e.Code, e.Name, e.Designation, e.IsActive, e.Joining, e.Relieving, current is null ? null : View(current, last), mine.Count);
        }).ToList();
    }

    public async Task<IReadOnlyList<SalaryStructureView>> HistoryAsync(EmployeeType type, Guid employeeId, CancellationToken ct)
    {
        Require();
        var last = await LastFinalizedMonthAsync(ct);
        return (await db.EmployeeSalaryStructures.AsNoTracking().Where(s => s.EmployeeId == employeeId && s.EmployeeType == type).OrderByDescending(s => s.EffectiveFrom).ToListAsync(ct))
            .Select(s => View(s, last)).ToList();
    }

    public async Task<SalaryStructureView> SaveStructureAsync(Guid? id, SaveSalaryStructureRequest req, CancellationToken ct)
    {
        Require();
        await structureValidator.ValidateAndThrowAsync(req, ct);
        var emp = (await EmployeesAsync(ct)).FirstOrDefault(e => e.Id == req.EmployeeId && e.Type == req.EmployeeType) ?? throw new NotFoundException("Employee");
        var last = await LastFinalizedMonthAsync(ct);
        if (last is { } l && req.EffectiveFrom <= l)
            throw new BusinessRuleException($"Payroll up to {l:MMMM yyyy} is finalized. A new salary can take effect from {l.AddMonths(1):MMMM yyyy}.");
        var row = id is null ? null : await db.EmployeeSalaryStructures.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Salary");
        if (row is not null && last is { } l2 && row.EffectiveFrom <= l2) throw new BusinessRuleException("This salary was used in a finalized payroll. Add a revision from a later month instead.");
        if (await db.EmployeeSalaryStructures.AnyAsync(s => s.Id != id && s.EmployeeId == req.EmployeeId && s.EmployeeType == req.EmployeeType && s.EffectiveFrom == req.EffectiveFrom, ct))
            throw new ConflictException("There is already a salary from that month. Edit it instead.");
        if (row is null) db.EmployeeSalaryStructures.Add(row = new EmployeeSalaryStructure { EmployeeId = emp.Id, EmployeeType = emp.Type });
        row.EffectiveFrom = req.EffectiveFrom;
        row.Basic = req.Basic;
        row.ComponentsJson = JsonSerializer.Serialize(req.Components.Select(c => c with { Name = c.Name.Trim() }), Json);
        row.Remarks = string.IsNullOrWhiteSpace(req.Remarks) ? null : req.Remarks.Trim();
        var check = View(row, last);
        if (check.MonthlyNet < 0) throw new BusinessRuleException("Deductions are more than the earnings.");
        await db.SaveChangesAsync(ct);
        return View(row, last);
    }

    public async Task DeleteStructureAsync(Guid id, CancellationToken ct)
    {
        Require();
        var row = await db.EmployeeSalaryStructures.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Salary");
        if (await LastFinalizedMonthAsync(ct) is { } l && row.EffectiveFrom <= l) throw new BusinessRuleException("This salary was used in a finalized payroll and is kept.");
        db.EmployeeSalaryStructures.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Monthly payroll ----------------

    private static void CheckMonth(int year, int month)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new BusinessRuleException("Choose a valid month.");
    }

    /// <summary>Computes a line for each employee for the month from structures, unpaid leave, absences and adjustments.</summary>
    private async Task<List<PayrollLine>> ComputeAsync(int year, int month, IReadOnlyCollection<Guid>? onlyEmployees, CancellationToken ct)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var days = last.Day;
        var emps = (await EmployeesAsync(ct)).Where(e => e.Joining <= last && (e.Relieving is null || e.Relieving >= first) && (onlyEmployees is null || onlyEmployees.Contains(e.Id))).ToList();
        var structures = await db.EmployeeSalaryStructures.AsNoTracking().Where(s => s.EffectiveFrom <= last).ToListAsync(ct);
        var cal = await calendar.RangeAsync(first, last, ct);
        var unpaid = await db.EmployeeLeaves.AsNoTracking().Where(l => l.Status == LeaveStatus.Approved && !l.LeaveType.IsPaid && l.FromDate <= last && l.ToDate >= first)
            .Select(l => new { l.EmployeeId, l.EmployeeType, l.FromDate, l.ToDate, l.IsHalfDay }).ToListAsync(ct);
        var absences = await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date >= first && a.Date <= last && a.Status == AttendanceStatus.Absent)
            .Select(a => new { a.EmployeeId, a.EmployeeType, a.Date }).ToListAsync(ct);
        var adjustments = await db.PayrollAdjustments.AsNoTracking().Where(a => a.Year == year && a.Month == month).ToListAsync(ct);

        var lines = new List<PayrollLine>();
        foreach (var e in emps)
        {
            var from = e.Joining > first ? e.Joining : first;
            var to = e.Relieving is { } r && r < last ? r : last;
            var employed = to.DayNumber - from.DayNumber + 1;
            var lopDates = new HashSet<DateOnly>();
            decimal lop = 0;
            foreach (var l in unpaid.Where(l => l.EmployeeId == e.Id && l.EmployeeType == e.Type))
                for (var d = l.FromDate < from ? from : l.FromDate; d <= l.ToDate && d <= to; d = d.AddDays(1))
                    if (cal.IsWorkingDay(d) && lopDates.Add(d)) lop += l.IsHalfDay ? 0.5m : 1m;
            foreach (var a in absences.Where(a => a.EmployeeId == e.Id && a.EmployeeType == e.Type && a.Date >= from && a.Date <= to))
                if (cal.IsWorkingDay(a.Date) && lopDates.Add(a.Date)) lop += 1;
            var adj = adjustments.Where(a => a.EmployeeId == e.Id && a.EmployeeType == e.Type).ToList();
            var adjViews = adj.Select(a => new AdjustmentView(a.Id, a.Label, a.Amount)).ToList();
            var st = structures.Where(s => s.EmployeeId == e.Id && s.EmployeeType == e.Type).OrderByDescending(s => s.EffectiveFrom).FirstOrDefault();
            if (st is null)
            {
                lines.Add(new PayrollLine(e.Id, e.Type, e.Code, e.Name, e.Designation, null, days, 0, lop, 0, 0, 0, 0, 0, 0, [], adjViews, "Preview", null, null, "No salary set", false));
                continue;
            }
            var res = PayrollMath.Compute(st.Basic, Components(st.ComponentsJson), days, employed, lop, adj.Select(a => (a.Label, a.Amount)).ToList());
            lines.Add(new PayrollLine(e.Id, e.Type, e.Code, e.Name, e.Designation, null, days, res.PayableDays, lop, res.LopAmount, res.Basic, res.Allowances, res.Gross,
                res.Deductions, res.Net, res.Lines, adjViews, "Preview", null, null, res.Net < 0 ? "Deductions are more than the pay" : null, false));
        }
        return lines;
    }

    private static PayrollLine FromSalary(EmployeeSalary s, IReadOnlyList<AdjustmentView> adj) =>
        new(s.EmployeeId, s.EmployeeType, s.EmployeeCode ?? "", s.EmployeeName ?? "", s.Designation, s.Id, s.DaysInMonth, s.PayableDays, s.LopDays, s.LopAmount, s.Basic,
            s.Allowances, s.GrossEarnings, s.Deductions, s.NetPay, JsonSerializer.Deserialize<List<PayslipLine>>(s.BreakdownJson, Json) ?? [], adj,
            s.ReversalOfSalaryId is not null ? "Reversal" : s.IsReversed ? "Corrected" : s.PaidOn is not null ? "Paid" : "Finalized", s.PaidOn, s.PaymentReference, null,
            false);

    public async Task<PayrollMonthView> MonthAsync(int year, int month, CancellationToken ct)
    {
        Require();
        CheckMonth(year, month);
        var run = await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Year == year && r.Month == month, ct);
        var today = await calendar.TodayAsync(ct);
        var lastDay = new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);
        var adjustments = await db.PayrollAdjustments.AsNoTracking().Where(a => a.Year == year && a.Month == month).ToListAsync(ct);
        AdjustmentView[] AdjFor(Guid emp, EmployeeType t) => adjustments.Where(a => a.EmployeeId == emp && a.EmployeeType == t).Select(a => new AdjustmentView(a.Id, a.Label, a.Amount)).ToArray();
        var notes = new List<string>();
        if (run is null)
        {
            var lines = await ComputeAsync(year, month, null, ct);
            string? blocked = lastDay > today ? $"{new DateOnly(year, month, 1):MMMM yyyy} can be finalized from {lastDay:dd MMM}." : null;
            if (lines.Any(l => l.Problem == "Deductions are more than the pay")) blocked ??= "Some employees' deductions are more than their pay. Fix the adjustments first.";
            var missing = lines.Count(l => l.Problem == "No salary set");
            if (missing > 0) notes.Add($"{missing} employee{(missing == 1 ? " has" : "s have")} no salary set and won't be paid this month.");
            var paidLines = lines.Where(l => l.Problem is null).ToList();
            return new PayrollMonthView(year, month, "Open", lines, new PayrollTotals(paidLines.Count, paidLines.Sum(l => l.GrossEarnings), paidLines.Sum(l => l.Deductions), paidLines.Sum(l => l.NetPay), 0),
                null, null, blocked is null, blocked, notes);
        }
        var salaries = await db.EmployeeSalaries.AsNoTracking().Where(s => s.PayrollRunId == run.Id).OrderBy(s => s.EmployeeCode).ThenBy(s => s.CreatedAt).ToListAsync(ct);
        var rows = salaries.Select(s => FromSalary(s, AdjFor(s.EmployeeId, s.EmployeeType)) with
        {
            IsCorrection = s.ReversalOfSalaryId == null && !s.IsReversed && salaries.Any(o => o.EmployeeId == s.EmployeeId && o.EmployeeType == s.EmployeeType && o.IsReversed)
        }).ToList();
        var effective = salaries.Where(s => !s.IsReversed && s.ReversalOfSalaryId == null).ToList();
        var by = await db.Users.Where(u => u.Id == run.FinalizedBy).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        notes.Add("Finalized salaries can't be edited. Use Correct to reverse one and recalculate it (for example after a leave correction or a new adjustment).");
        return new PayrollMonthView(year, month, run.Status == PayrollStatus.Paid ? "Paid" : "Finalized", rows,
            new PayrollTotals(effective.Count, effective.Sum(s => s.GrossEarnings), effective.Sum(s => s.Deductions), effective.Sum(s => s.NetPay), effective.Where(s => s.PaidOn != null).Sum(s => s.NetPay)),
            by, run.FinalizedAt, false, "Already finalized.", notes);
    }

    public async Task<PayrollMonthView> AddAdjustmentAsync(int year, int month, AddAdjustmentRequest req, CancellationToken ct)
    {
        Require();
        CheckMonth(year, month);
        await adjustmentValidator.ValidateAndThrowAsync(req, ct);
        if (!(await EmployeesAsync(ct)).Any(e => e.Id == req.EmployeeId && e.Type == req.EmployeeType)) throw new NotFoundException("Employee");
        db.PayrollAdjustments.Add(new PayrollAdjustment { EmployeeId = req.EmployeeId, EmployeeType = req.EmployeeType, Year = year, Month = month, Label = req.Label.Trim(), Amount = req.Amount });
        await db.SaveChangesAsync(ct);
        return await MonthAsync(year, month, ct);
    }

    public async Task<PayrollMonthView> DeleteAdjustmentAsync(Guid id, CancellationToken ct)
    {
        Require();
        var a = await db.PayrollAdjustments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Adjustment");
        db.PayrollAdjustments.Remove(a);
        await db.SaveChangesAsync(ct);
        return await MonthAsync(a.Year, a.Month, ct);
    }

    private EmployeeSalary ToSalary(PayrollLine l, int year, int month, Guid runId) => new()
    {
        EmployeeId = l.EmployeeId, EmployeeType = l.EmployeeType, Year = year, Month = month, Basic = l.Basic, Allowances = l.Allowances, Deductions = l.Deductions,
        NetPay = l.NetPay, PayrollRunId = runId, DaysInMonth = l.DaysInMonth, PayableDays = l.PayableDays, LopDays = l.LopDays, LopAmount = l.LopAmount,
        GrossEarnings = l.GrossEarnings, BreakdownJson = JsonSerializer.Serialize(l.Lines, Json), EmployeeName = l.FullName, EmployeeCode = l.EmployeeCode, Designation = l.Designation
    };

    /// <summary>Freezes the month: one immutable salary row per employee with a salary set. Later changes go through Correct.</summary>
    public async Task<PayrollMonthView> FinalizeAsync(int year, int month, CancellationToken ct)
    {
        var view = await MonthAsync(year, month, ct);
        if (!view.CanFinalize) throw new BusinessRuleException(view.FinalizeBlockedReason ?? "This month can't be finalized.");
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.PayrollRuns.AnyAsync(r => r.Year == year && r.Month == month, ct)) throw new ConflictException("This month was just finalized.");
            var run = new PayrollRun { Year = year, Month = month, FinalizedBy = UserId, FinalizedAt = clock.UtcNow };
            db.PayrollRuns.Add(run);
            foreach (var l in view.Lines.Where(l => l.Problem is null)) db.EmployeeSalaries.Add(ToSalary(l, year, month, run.Id));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await MonthAsync(year, month, ct);
    }

    /// <summary>Reverses a finalized salary (negative row) and adds a recalculated one from today's data, with the reason in the audit log.</summary>
    public async Task<PayrollMonthView> CorrectAsync(Guid salaryId, CorrectSalaryRequest req, CancellationToken ct)
    {
        Require();
        if (string.IsNullOrWhiteSpace(req.Reason) || req.Reason.Length > 300) throw new BusinessRuleException("Give a reason (up to 300 characters).");
        var s = await db.EmployeeSalaries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == salaryId, ct) ?? throw new NotFoundException("Salary");
        if (s.ReversalOfSalaryId is not null || s.IsReversed) throw new BusinessRuleException("This salary has already been corrected.");
        var line = (await ComputeAsync(s.Year, s.Month, [s.EmployeeId], ct)).FirstOrDefault(l => l.EmployeeType == s.EmployeeType)
                   ?? throw new BusinessRuleException("The employee isn't payable in that month any more.");
        if (line.Problem is not null) throw new BusinessRuleException(line.Problem);
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var orig = await db.EmployeeSalaries.FirstAsync(x => x.Id == salaryId, ct);
            if (orig.IsReversed) throw new ConflictException("This salary was just corrected.");
            orig.IsReversed = true;
            db.EmployeeSalaries.Add(new EmployeeSalary
            {
                EmployeeId = orig.EmployeeId, EmployeeType = orig.EmployeeType, Year = orig.Year, Month = orig.Month, Basic = -orig.Basic, Allowances = -orig.Allowances,
                Deductions = -orig.Deductions, NetPay = -orig.NetPay, GrossEarnings = -orig.GrossEarnings, LopAmount = -orig.LopAmount, PayrollRunId = orig.PayrollRunId,
                DaysInMonth = orig.DaysInMonth, PayableDays = 0, LopDays = 0, BreakdownJson = "[]", ReversalOfSalaryId = orig.Id, EmployeeName = orig.EmployeeName,
                EmployeeCode = orig.EmployeeCode, Designation = orig.Designation, PaymentReference = $"Reversal: {req.Reason.Trim()}"
            });
            db.EmployeeSalaries.Add(ToSalary(line, orig.Year, orig.Month, orig.PayrollRunId!.Value));
            db.AuditLogs.Add(new AuditLog
            {
                SchoolId = orig.SchoolId, UserId = caller.UserId, Action = "SalaryCorrected", EntityType = nameof(EmployeeSalary), EntityId = orig.Id.ToString(),
                ChangesJson = JsonSerializer.Serialize(new { req.Reason, before = orig.NetPay, after = line.NetPay }), IpAddress = caller.IpAddress, CreatedAt = clock.UtcNow
            });
            var run = await db.PayrollRuns.FirstAsync(r => r.Id == orig.PayrollRunId, ct);
            run.Status = PayrollStatus.Finalized;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await MonthAsync(s.Year, s.Month, ct);
    }

    public async Task<PayrollMonthView> PayAsync(int year, int month, PaySalariesRequest req, CancellationToken ct)
    {
        Require();
        await payValidator.ValidateAndThrowAsync(req, ct);
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Year == year && r.Month == month, ct) ?? throw new BusinessRuleException("Finalize the month first.");
        if (req.PaidOn < new DateOnly(year, month, 1)) throw new BusinessRuleException("The payment date can't be before the month.");
        if (req.PaidOn > (await calendar.TodayAsync(ct))) throw new BusinessRuleException("The payment date can't be in the future.");
        var q = db.EmployeeSalaries.Where(s => s.PayrollRunId == run.Id && s.PaidOn == null && !s.IsReversed && s.ReversalOfSalaryId == null);
        if (req.SalaryIds is { Count: > 0 } ids) q = q.Where(s => ids.Contains(s.Id));
        var rows = await q.ToListAsync(ct);
        if (rows.Count == 0) throw new BusinessRuleException("Nothing left to mark as paid.");
        foreach (var s in rows) { s.PaidOn = req.PaidOn; s.PaymentReference = req.Reference.Trim(); }
        await db.SaveChangesAsync(ct);
        if (!await db.EmployeeSalaries.AnyAsync(s => s.PayrollRunId == run.Id && s.PaidOn == null && !s.IsReversed && s.ReversalOfSalaryId == null, ct))
        {
            run.Status = PayrollStatus.Paid;
            await db.SaveChangesAsync(ct);
        }
        return await MonthAsync(year, month, ct);
    }

    public async Task<(byte[] Content, string FileName)> RegisterExcelAsync(int year, int month, CancellationToken ct)
    {
        var v = await MonthAsync(year, month, ct);
        var rows = v.Lines.Where(l => l.Problem is null).Select(l => (IReadOnlyList<object?>)[l.EmployeeCode, l.FullName, l.Designation, l.EmployeeType.ToString(), l.DaysInMonth, l.PayableDays,
            l.LopDays, l.Basic, l.Allowances, l.GrossEarnings, l.Deductions, l.NetPay, l.Status, l.PaidOn?.ToString("yyyy-MM-dd"), l.PaymentReference]).ToList();
        var title = new DateOnly(year, month, 1).ToString("MMMM yyyy");
        return (sheets.Write([new Sheet($"Salary {title}", ["Code", "Name", "Designation", "Type", "Days", "Payable days", "LOP days", "Basic", "Allowances", "Gross", "Deductions", "Net pay", "Status", "Paid on", "Reference"],
            rows, [$"Salary register for {title} ({v.Status}). Net total ₹{v.Totals.Net:#,##0}."])]), $"salary-register-{year}-{month:D2}.xlsx");
    }

    // ---------------- Payslips ----------------

    private async Task<EmployeeSalary> OwnOrManagedAsync(Guid salaryId, CancellationToken ct)
    {
        var s = await db.EmployeeSalaries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == salaryId, ct) ?? throw new NotFoundException("Payslip");
        if (caller.HasPermission(P.SalaryManage)) return s;
        var uid = UserId;
        var mine = s.EmployeeType == EmployeeType.Teacher
            ? await db.Teachers.AnyAsync(t => t.Id == s.EmployeeId && t.UserId == uid, ct)
            : await db.Staff.AnyAsync(t => t.Id == s.EmployeeId && t.UserId == uid, ct);
        if (!mine) throw new ForbiddenException("You can only see your own payslips.");
        return s;
    }

    public async Task<PayslipView> PayslipAsync(Guid salaryId, CancellationToken ct)
    {
        var s = await OwnOrManagedAsync(salaryId, ct);
        if (s.ReversalOfSalaryId is not null) throw new BusinessRuleException("A reversal entry has no payslip.");
        var corrected = await db.EmployeeSalaries.AnyAsync(o => o.PayrollRunId == s.PayrollRunId && o.EmployeeId == s.EmployeeId && o.IsReversed && o.Id != s.Id && o.CreatedAt < s.CreatedAt, ct);
        return new PayslipView(s.Id, s.Year, s.Month, s.EmployeeName ?? "", s.EmployeeCode, s.Designation, s.EmployeeType, s.DaysInMonth, s.PayableDays, s.LopDays, s.LopAmount,
            JsonSerializer.Deserialize<List<PayslipLine>>(s.BreakdownJson, Json) ?? [], s.GrossEarnings, s.Deductions, s.NetPay, FeeMath.InWords(s.NetPay), s.PaidOn, s.PaymentReference,
            s.IsReversed, corrected);
    }

    public async Task<(byte[] Content, string FileName)> PayslipPdfAsync(Guid salaryId, CancellationToken ct)
    {
        var v = await PayslipAsync(salaryId, ct);
        return (pdf.Render(v, await headers.GetAsync(ct)), $"payslip-{v.EmployeeCode}-{v.Year}-{v.Month:D2}.pdf");
    }

    /// <summary>The signed-in employee's own payslips (finalized months only; reversal rows hidden).</summary>
    public async Task<IReadOnlyList<MyPayslip>> MineAsync(CancellationToken ct)
    {
        var uid = UserId;
        var t = await db.Teachers.Where(x => x.UserId == uid).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var st = await db.Staff.Where(x => x.UserId == uid).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (t is null && st is null) return [];
        return await db.EmployeeSalaries.AsNoTracking()
            .Where(s => s.ReversalOfSalaryId == null && ((t != null && s.EmployeeType == EmployeeType.Teacher && s.EmployeeId == t) || (st != null && s.EmployeeType == EmployeeType.Staff && s.EmployeeId == st)))
            .OrderByDescending(s => s.Year).ThenByDescending(s => s.Month).ThenByDescending(s => s.CreatedAt)
            .Select(s => new MyPayslip(s.Id, s.Year, s.Month, s.GrossEarnings, s.Deductions, s.NetPay, s.PaidOn, s.IsReversed)).ToListAsync(ct);
    }
}
