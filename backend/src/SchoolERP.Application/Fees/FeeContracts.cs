using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

// ---------------- Settings & masters ----------------

public sealed record FeeSettings(string ReceiptPrefix, bool RequireClearanceForTc, bool AutomaticLateFees)
{
    public static readonly FeeSettings Default = new("RCT", true, true);
}

public sealed class FeeSettingsValidator : AbstractValidator<FeeSettings>
{
    public FeeSettingsValidator() =>
        RuleFor(x => x.ReceiptPrefix).NotEmpty().MaximumLength(12).Matches("^[A-Za-z0-9-]+$").WithMessage("Use letters, digits or '-' only.");
}

public sealed record FeeHeadView(Guid Id, string Code, string Name, bool IsRefundable, bool IsOptional, int DisplayOrder, bool InUse);
public sealed record SaveFeeHeadRequest(string Code, string Name, bool IsRefundable, bool IsOptional, int DisplayOrder);

public sealed class SaveFeeHeadValidator : AbstractValidator<SaveFeeHeadRequest>
{
    public SaveFeeHeadValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Z0-9_]+$").WithMessage("Use capital letters, digits or '_'.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 999);
    }
}

public sealed record LateFeeRuleView(Guid Id, string Name, LateFeeType Type, decimal Value, int GracePeriodDays, decimal? MaximumAmount, bool IsActive, string Summary);
public sealed record SaveLateFeeRuleRequest(string Name, LateFeeType Type, decimal Value, int GracePeriodDays, decimal? MaximumAmount, bool IsActive);

public sealed class SaveLateFeeRuleValidator : AbstractValidator<SaveLateFeeRuleRequest>
{
    public SaveLateFeeRuleValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Value).GreaterThan(0).LessThanOrEqualTo(100000);
        RuleFor(x => x.Value).LessThanOrEqualTo(100).When(x => x.Type == LateFeeType.Percentage).WithMessage("A percentage can't be more than 100.");
        RuleFor(x => x.GracePeriodDays).InclusiveBetween(0, 90);
        RuleFor(x => x.MaximumAmount).GreaterThan(0).When(x => x.MaximumAmount.HasValue);
        RuleFor(x => x.MaximumAmount).NotNull().When(x => x.Type == LateFeeType.PerDay).WithMessage("A per-day late fee needs a maximum.");
    }
}

public sealed record DiscountView(Guid Id, string Name, ConcessionKind Kind, DiscountType Type, decimal Value, Guid? HeadId, string? HeadName, bool IsActive);
public sealed record SaveDiscountRequest(string Name, ConcessionKind Kind, DiscountType Type, decimal Value, Guid? HeadId, bool IsActive);

public sealed class SaveDiscountValidator : AbstractValidator<SaveDiscountRequest>
{
    public SaveDiscountValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Value).GreaterThan(0);
        RuleFor(x => x.Value).LessThanOrEqualTo(100).When(x => x.Type == DiscountType.Percentage);
    }
}

// ---------------- Structures ----------------

public sealed record StructureItemDto(Guid HeadId, decimal Amount, FeeFrequency Frequency);
public sealed record InstallmentDto(Guid? Id, string Name, DateOnly DueDate, int GracePeriodDays, decimal SharePercent, Guid? LateFeeRuleId);

public sealed record SaveStructureRequest(Guid AcademicSessionId, Guid ClassId, Guid? SectionId, string Name,
    IReadOnlyList<StructureItemDto> Items, IReadOnlyList<InstallmentDto> Installments);

public sealed class SaveStructureValidator : AbstractValidator<SaveStructureRequest>
{
    public SaveStructureValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Items).NotEmpty().WithMessage("Add at least one fee head.");
        RuleFor(x => x.Items).Must(i => i.Select(x => x.HeadId).Distinct().Count() == i.Count).WithMessage("Each fee head can appear only once.");
        RuleForEach(x => x.Items).ChildRules(i => i.RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000));
        RuleFor(x => x.Installments).NotEmpty().WithMessage("Add at least one installment.");
        RuleFor(x => x.Installments).Must(i => i.Count <= 12).WithMessage("At most 12 installments.");
        RuleFor(x => x.Installments).Must(i => Math.Abs(i.Sum(x => x.SharePercent) - 100m) < 0.01m)
            .WithMessage("Installment shares must add up to 100%.");
        RuleFor(x => x.Installments).Must(i => i.Select(x => x.DueDate).Distinct().Count() == i.Count).WithMessage("Two installments can't fall due on the same date.");
        RuleForEach(x => x.Installments).ChildRules(i =>
        {
            i.RuleFor(x => x.Name).NotEmpty().MaximumLength(60);
            i.RuleFor(x => x.SharePercent).GreaterThan(0).LessThanOrEqualTo(100);
            i.RuleFor(x => x.GracePeriodDays).InclusiveBetween(0, 90);
        });
    }
}

public sealed record StructureListItem(Guid Id, string Name, Guid AcademicSessionId, Guid ClassId, string ClassName, Guid? SectionId, string? SectionName,
    decimal AnnualTotal, int Installments, int Students, int StudentsWithDemands, bool IsActive);

public sealed record StructureItemView(Guid HeadId, string HeadName, bool IsOptional, decimal Amount, FeeFrequency Frequency, decimal AnnualAmount);
public sealed record InstallmentView(Guid Id, string Name, int Sequence, DateOnly DueDate, int GracePeriodDays, decimal SharePercent, Guid? LateFeeRuleId,
    string? LateFeeRuleName, decimal Amount, bool HasDemands);

public sealed record StructureDetail(Guid Id, string Name, Guid AcademicSessionId, string SessionName, Guid ClassId, string ClassName, Guid? SectionId, string? SectionName,
    IReadOnlyList<StructureItemView> Items, IReadOnlyList<InstallmentView> Installments, decimal AnnualTotal, decimal AnnualTotalWithOptional, int Students, bool IsActive);

public sealed record CopyStructureRequest(IReadOnlyList<Guid> ClassIds, Guid? TargetSessionId);
public sealed record CopyResult(int Created, IReadOnlyList<string> Skipped);

public sealed record GenerateResult(int Students, int Created, int Updated, int Unchanged, int Locked, IReadOnlyList<string> Notes);

// ---------------- Student account ----------------

public sealed record FeeSummary(decimal Gross, decimal Discount, decimal LateFee, decimal Paid, decimal Outstanding, decimal Overdue, DateOnly? NextDueDate, decimal NextDueAmount);

public sealed record DemandView(Guid Id, Guid HeadId, string HeadName, string Description, Guid? InstallmentId, string? InstallmentName, DateOnly DueDate,
    decimal Gross, decimal Discount, decimal LateFee, decimal Net, decimal Paid, decimal Outstanding, DemandStatus Status, bool IsOverdue, bool IsCarryForward,
    bool LateFeeExempt, string SessionName);

public sealed record PaymentView(Guid Id, Guid? ReceiptId, string? ReceiptNumber, DateTime PaidAt, decimal Amount, PaymentMode Mode, string? InstrumentNumber,
    bool IsCancelled, bool IsReversal, string? CollectedBy, decimal Refunded);

public sealed record ConcessionView(Guid Id, ConcessionKind Kind, DiscountType Type, decimal Value, Guid? HeadId, string? HeadName, string Reason, string? ApprovedBy,
    bool IsActive, DateTime CreatedAt);

public sealed record OptionalHeadView(Guid HeadId, string HeadName, decimal AnnualAmount, bool OptedIn);

public sealed record RefundView(Guid Id, Guid StudentId, string StudentName, string AdmissionNumber, Guid PaymentId, string? ReceiptNumber, decimal PaymentAmount,
    decimal Amount, RefundReason Reason, string Notes, RefundStatus Status, string? RequestedBy, DateTime RequestedAt, string? ApprovedBy, DateTime? ApprovedAt,
    string? RejectionReason, PaymentMode? RefundMode, string? RefundReference, DateTime? CompletedAt, bool CancelDemands, bool CanApprove, bool CanComplete,
    PaymentMode PaymentMode, bool IsOnline);

public sealed record StudentFeeAccount(Guid StudentId, string StudentName, string AdmissionNumber, string? ClassName, string? SectionName, int? RollNumber,
    StudentStatus Status, DateOnly? LeftOn, string? FatherName, string? ParentMobile, Guid? AcademicSessionId, string? SessionName, Guid? StructureId, string? StructureName,
    FeeSummary Summary, IReadOnlyList<DemandView> Demands, IReadOnlyList<PaymentView> Payments, IReadOnlyList<ConcessionView> Concessions,
    IReadOnlyList<OptionalHeadView> OptionalHeads, IReadOnlyList<RefundView> Refunds, bool LateFeeExempt, bool HasSiblings,
    bool CanCollect, bool CanConfigure, bool CanConcede, bool CanCancelReceipts, bool CanRequestRefund);

public sealed record LedgerRow(DateTime EntryDate, LedgerEntryType EntryType, string Narration, decimal Debit, decimal Credit, decimal Balance, string SessionName);

public sealed record SetOptionalHeadsRequest(Guid AcademicSessionId, IReadOnlyList<Guid> HeadIds);

public sealed record AddConcessionRequest(Guid? DiscountId, ConcessionKind Kind, DiscountType Type, decimal Value, Guid? HeadId, string Reason);

public sealed class AddConcessionValidator : AbstractValidator<AddConcessionRequest>
{
    public AddConcessionValidator()
    {
        RuleFor(x => x.Value).GreaterThan(0);
        RuleFor(x => x.Value).LessThanOrEqualTo(100).When(x => x.Type == DiscountType.Percentage);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
    }
}

public sealed record AddChargeRequest(Guid HeadId, decimal Amount, DateOnly DueDate, string Description);

public sealed class AddChargeValidator : AbstractValidator<AddChargeRequest>
{
    public AddChargeValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(120);
    }
}

public sealed record WaiveRequest(decimal? Amount, string Reason);
public sealed class WaiveValidator : AbstractValidator<WaiveRequest>
{
    public WaiveValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Amount).GreaterThan(0).When(x => x.Amount.HasValue);
    }
}

public sealed record ReasonRequest(string Reason);
public sealed class ReasonValidator : AbstractValidator<ReasonRequest>
{
    public ReasonValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
}

public sealed record CarryForwardRequest(Guid FromSessionId, Guid ToSessionId);
public sealed record CarryForwardResult(int Students, decimal Amount);

// ---------------- Collection ----------------

public sealed record ShiftView(Guid Id, Guid CashierUserId, string CashierName, DateOnly BusinessDate, DateTime OpenedAt, DateTime? ClosedAt, decimal OpeningBalance,
    decimal CashCollected, decimal NonCashCollected, int Receipts, decimal ExpectedCash, decimal? DeclaredClosingCash, decimal? Variance, string? VerifiedBy, bool IsMine,
    IReadOnlyDictionary<string, decimal> ByMode);

public sealed record OpenShiftRequest(decimal OpeningBalance);
public sealed record CloseShiftRequest(decimal DeclaredClosingCash);

public sealed record CollectRequest(decimal Amount, PaymentMode Mode, string? InstrumentNumber, string? BankName, IReadOnlyList<Guid>? DemandIds, string? Remarks, string IdempotencyKey);

public sealed class CollectValidator : AbstractValidator<CollectRequest>
{
    public static readonly PaymentMode[] CounterModes = [PaymentMode.Cash, PaymentMode.Cheque, PaymentMode.Upi, PaymentMode.BankTransfer, PaymentMode.CreditCard, PaymentMode.DebitCard];

    public CollectValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true);
        RuleFor(x => x.Mode).Must(m => CounterModes.Contains(m)).WithMessage("Online gateway payments can't be entered at the counter.");
        RuleFor(x => x.InstrumentNumber).NotEmpty().When(x => x.Mode is PaymentMode.Cheque or PaymentMode.Upi or PaymentMode.BankTransfer)
            .WithMessage("Enter the cheque number or transaction reference.");
        RuleFor(x => x.InstrumentNumber).MaximumLength(50);
        RuleFor(x => x.BankName).NotEmpty().When(x => x.Mode == PaymentMode.Cheque).WithMessage("Enter the bank name for a cheque.");
        RuleFor(x => x.BankName).MaximumLength(80);
        RuleFor(x => x.Remarks).MaximumLength(300);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(64);
    }
}

public sealed record ReceiptLine(string Head, string Description, string? Installment, decimal Amount);

/// <summary>Frozen content of a receipt (stored as JSON so reprints match the original exactly).</summary>
public sealed record ReceiptSnapshot(string ReceiptNumber, DateTime IssuedAt, string IssuedLocal, string StudentName, string AdmissionNumber, string? ClassName, string? SectionName,
    int? RollNumber, string? FatherName, string SessionName, IReadOnlyList<ReceiptLine> Lines, decimal Amount, string AmountInWords, PaymentMode Mode,
    string? InstrumentNumber, string? BankName, decimal BalanceAfter, string? CollectedBy, string? Remarks);

public sealed record ReceiptView(Guid Id, Guid StudentId, Guid PaymentId, ReceiptSnapshot Snapshot, bool IsCancelled, string? CancellationReason, string? CancelledBy,
    int DuplicatePrintCount, bool CanCancel);

public sealed record ReceiptListItem(Guid Id, string ReceiptNumber, DateTime IssuedAt, Guid StudentId, string StudentName, string AdmissionNumber, string? ClassLabel,
    decimal Amount, PaymentMode Mode, string? CollectedBy, bool IsCancelled);

public sealed record ReceiptQuery
{
    public string? Search { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public PaymentMode? Mode { get; init; }
    public bool? Cancelled { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

// ---------------- Refunds & settlement ----------------

public sealed record RequestRefundRequest(Guid PaymentId, decimal Amount, RefundReason Reason, string Notes, bool CancelDemands);

public sealed class RequestRefundValidator : AbstractValidator<RequestRefundRequest>
{
    public RequestRefundValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(12, 2, true);
        RuleFor(x => x.Notes).NotEmpty().MaximumLength(500);
    }
}

public sealed record CompleteRefundRequest(PaymentMode Mode, string? Reference);
public sealed class CompleteRefundValidator : AbstractValidator<CompleteRefundRequest>
{
    public CompleteRefundValidator()
    {
        RuleFor(x => x.Mode).Must(m => CollectValidator.CounterModes.Contains(m) || m is PaymentMode.Razorpay or PaymentMode.Cashfree).WithMessage("Choose how the money goes back.");
        RuleFor(x => x.Reference).NotEmpty().When(x => CollectValidator.CounterModes.Contains(x.Mode) && x.Mode != PaymentMode.Cash).WithMessage("Enter the cheque number or transaction reference.");
        RuleFor(x => x.Reference).MaximumLength(50);
    }
}

public sealed record SettlementDemand(Guid DemandId, string Description, DateOnly DueDate, decimal Net, decimal Paid, decimal Outstanding);
public sealed record SettlementRefundable(Guid PaymentId, string? ReceiptNumber, string Description, decimal Amount, Guid DemandId);

public sealed record SettlementPreview(Guid StudentId, string StudentName, DateOnly LeavingDate, decimal DuesToCollect, IReadOnlyList<SettlementDemand> Dues,
    decimal ToCancel, IReadOnlyList<SettlementDemand> FutureUnpaid, decimal Refundable, IReadOnlyList<SettlementRefundable> Refundables,
    bool AlreadySettled, DateTime? SettledAt, bool TcBlocked);

public sealed record SettleRequest(DateOnly LeavingDate, bool WaiveDues, bool RequestRefunds, string? Notes);

// ---------------- Reports ----------------

public sealed record CollectionRow(DateOnly Date, string ReceiptNumber, string StudentName, string AdmissionNumber, string? ClassLabel, PaymentMode Mode,
    decimal Amount, string? CollectedBy, bool IsCancelled);

public sealed record CollectionReportDto(DateOnly From, DateOnly To, decimal Total, int Receipts, IReadOnlyDictionary<string, decimal> ByMode,
    IReadOnlyList<NamedAmount> ByHead, IReadOnlyList<DayAmount> ByDay, IReadOnlyList<NamedAmount> ByCashier, IReadOnlyList<CollectionRow> Rows);

public sealed record NamedAmount(string Name, decimal Amount);
public sealed record DayAmount(DateOnly Date, decimal Amount);

public sealed record DefaulterRow(Guid StudentId, string StudentName, string AdmissionNumber, string? ClassName, string? SectionName, int? RollNumber,
    string? ParentName, string? ParentMobile, decimal Overdue, decimal Outstanding, DateOnly OldestDue, int DaysOverdue, int InstallmentsOverdue);

public sealed record DefaulterQuery(Guid? ClassId, Guid? SectionId, int MinDays = 0);

public sealed record ClassSummaryRow(Guid ClassId, string ClassName, int Students, decimal Gross, decimal Discount, decimal LateFee, decimal Collected, decimal Outstanding,
    decimal Overdue, decimal CollectionRate);

public sealed record FeeSummaryReport(string SessionName, IReadOnlyList<ClassSummaryRow> Classes, IReadOnlyList<NamedAmount> HeadDemand, IReadOnlyList<NamedAmount> HeadCollected,
    ClassSummaryRow Total);

public sealed record ConcessionRow(Guid StudentId, string StudentName, string AdmissionNumber, string? ClassLabel, ConcessionKind Kind, string Terms, string? HeadName,
    decimal AmountThisSession, string Reason, string? ApprovedBy);

public sealed record RemindRequest(IReadOnlyList<Guid> StudentIds);
public sealed record RemindResult(int Students, int Recipients);

public sealed record FeeDashboard(decimal TodayCollection, int TodayReceipts, decimal MonthCollection, decimal SessionCollected, decimal SessionOutstanding,
    decimal SessionOverdue, int StudentsOverdue, int RefundsPending, int OpenShifts, IReadOnlyList<DayAmount> Last7Days, IReadOnlyList<ReceiptListItem> Recent);
