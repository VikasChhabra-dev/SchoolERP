using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payroll;

/// <summary>An earning or deduction on top of basic pay: a fixed monthly amount, or a percentage of basic.</summary>
public sealed record SalaryComponent(string Name, SalaryComponentKind Kind, bool PercentOfBasic, decimal Value);

public sealed record SaveSalaryStructureRequest(Guid EmployeeId, EmployeeType EmployeeType, DateOnly EffectiveFrom, decimal Basic,
    IReadOnlyList<SalaryComponent> Components, string? Remarks);

public sealed class SaveSalaryStructureValidator : AbstractValidator<SaveSalaryStructureRequest>
{
    public SaveSalaryStructureValidator()
    {
        RuleFor(x => x.Basic).GreaterThan(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x.EffectiveFrom).Must(d => d.Day == 1).WithMessage("A salary takes effect from the 1st of a month.");
        RuleFor(x => x.Components).Must(c => c.Count <= 20).WithMessage("At most 20 components.");
        RuleFor(x => x.Components).Must(c => c.Select(x => x.Name.Trim().ToLowerInvariant()).Distinct().Count() == c.Count).WithMessage("Component names must be different.");
        RuleForEach(x => x.Components).ChildRules(c =>
        {
            c.RuleFor(x => x.Name).NotEmpty().MaximumLength(40);
            c.RuleFor(x => x.Value).GreaterThan(0).LessThanOrEqualTo(10_000_000);
            c.RuleFor(x => x.Value).LessThanOrEqualTo(100).When(x => x.PercentOfBasic).WithMessage("A percentage can't be more than 100.");
        });
        RuleFor(x => x.Remarks).MaximumLength(300);
    }
}

public sealed record SalaryStructureView(Guid Id, Guid EmployeeId, EmployeeType EmployeeType, DateOnly EffectiveFrom, decimal Basic, IReadOnlyList<SalaryComponent> Components,
    decimal MonthlyGross, decimal MonthlyDeductions, decimal MonthlyNet, string? Remarks, bool Editable);

public sealed record EmployeePayRow(Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string FullName, string? Designation, bool IsActive,
    DateOnly JoiningDate, DateOnly? RelievingDate, SalaryStructureView? Current, int Revisions);

public sealed record PayslipLine(string Label, SalaryComponentKind Kind, decimal Amount);

public sealed record AdjustmentView(Guid Id, string Label, decimal Amount);

public sealed record PayrollLine(Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string FullName, string? Designation, Guid? SalaryId,
    int DaysInMonth, decimal PayableDays, decimal LopDays, decimal LopAmount, decimal Basic, decimal Allowances, decimal GrossEarnings, decimal Deductions, decimal NetPay,
    IReadOnlyList<PayslipLine> Lines, IReadOnlyList<AdjustmentView> Adjustments, string Status, DateOnly? PaidOn, string? PaymentReference, string? Problem, bool IsCorrection);

public sealed record PayrollTotals(int Employees, decimal Gross, decimal Deductions, decimal Net, decimal Paid);

public sealed record PayrollMonthView(int Year, int Month, string Status, IReadOnlyList<PayrollLine> Lines, PayrollTotals Totals, string? FinalizedBy, DateTime? FinalizedAt,
    bool CanFinalize, string? FinalizeBlockedReason, IReadOnlyList<string> Notes);

public sealed record AddAdjustmentRequest(Guid EmployeeId, EmployeeType EmployeeType, string Label, decimal Amount);

public sealed class AddAdjustmentValidator : AbstractValidator<AddAdjustmentRequest>
{
    public AddAdjustmentValidator()
    {
        RuleFor(x => x.Label).NotEmpty().MaximumLength(60);
        RuleFor(x => x.Amount).NotEqual(0).InclusiveBetween(-10_000_000, 10_000_000);
    }
}

public sealed record PaySalariesRequest(DateOnly PaidOn, string Reference, IReadOnlyList<Guid>? SalaryIds);

public sealed class PaySalariesValidator : AbstractValidator<PaySalariesRequest>
{
    public PaySalariesValidator() => RuleFor(x => x.Reference).NotEmpty().MaximumLength(60);
}

public sealed record CorrectSalaryRequest(string Reason);

public sealed record PayslipView(Guid SalaryId, int Year, int Month, string EmployeeName, string? EmployeeCode, string? Designation, EmployeeType EmployeeType,
    int DaysInMonth, decimal PayableDays, decimal LopDays, decimal LopAmount, IReadOnlyList<PayslipLine> Lines, decimal GrossEarnings, decimal Deductions, decimal NetPay,
    string NetInWords, DateOnly? PaidOn, string? PaymentReference, bool IsReversed, bool IsCorrection);

public sealed record MyPayslip(Guid SalaryId, int Year, int Month, decimal GrossEarnings, decimal Deductions, decimal NetPay, DateOnly? PaidOn, bool IsReversed);
