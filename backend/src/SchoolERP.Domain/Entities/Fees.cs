using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

// Money: numeric(18,2) + CurrencyCode on every amount-bearing row.
// Demands (what is owed) and payments (what was paid) are kept separate.
// StudentFeeLedger is the append-only double-entry-style source of truth for balances.

public class FeeCategory : SoftDeletableTenantEntity          // the "fee heads"
{
    public string Code { get; set; } = null!;                  // TUITION, TRANSPORT...
    public string Name { get; set; } = null!;
    public bool IsRefundable { get; set; }
    public bool IsOptional { get; set; }
    public int DisplayOrder { get; set; }
}

public class FeeStructure : SoftDeletableTenantEntity
{
    public Guid AcademicSessionId { get; set; }
    public AcademicSession AcademicSession { get; set; } = null!;
    public Guid ClassId { get; set; }
    public Guid? SectionId { get; set; }                       // null = whole class
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public ICollection<FeeStructureItem> Items { get; set; } = new List<FeeStructureItem>();
}

public class FeeStructureItem : TenantEntity
{
    public Guid FeeStructureId { get; set; }
    public FeeStructure FeeStructure { get; set; } = null!;
    public Guid FeeCategoryId { get; set; }
    public FeeCategory FeeCategory { get; set; } = null!;
    public decimal Amount { get; set; }                        // per occurrence
    public string CurrencyCode { get; set; } = "INR";
    public FeeFrequency Frequency { get; set; }
    public bool IsOptional { get; set; }
}

/// <summary>Installment plan of a structure: name, due date, grace, late-fee rule.</summary>
public class FeeInstallment : TenantEntity
{
    public Guid FeeStructureId { get; set; }
    public FeeStructure FeeStructure { get; set; } = null!;
    public string Name { get; set; } = null!;                  // "Q1 (Apr-Jun)"
    public int Sequence { get; set; }
    public DateOnly DueDate { get; set; }
    public int GracePeriodDays { get; set; }
    public decimal SharePercent { get; set; }                  // portion of annual amount
    public Guid? LateFeeRuleId { get; set; }
}

public class StudentFeeAssignment : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid FeeStructureId { get; set; }
    public FeeStructure FeeStructure { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public string? OptionalCategoryIdsJson { get; set; }       // opted-in optional heads
    public bool IsActive { get; set; } = true;
}

/// <summary>A single amount owed by a student for one fee head and installment.</summary>
public class FeeDemand : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public Guid? FeeInstallmentId { get; set; }
    public Guid FeeCategoryId { get; set; }
    public FeeCategory FeeCategory { get; set; } = null!;
    public decimal GrossAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal LateFeeAmount { get; set; }
    public decimal PaidAmount { get; set; }                     // maintained by backend in same txn as ledger
    public decimal NetAmount => GrossAmount - DiscountAmount + LateFeeAmount;
    public decimal Outstanding => NetAmount - PaidAmount;
    public string CurrencyCode { get; set; } = "INR";
    public DateOnly DueDate { get; set; }
    public DemandStatus Status { get; set; } = DemandStatus.Unpaid;
    public bool IsCarryForward { get; set; }                   // previous-session outstanding
    public string Description { get; set; } = null!;          // "Tuition fee · Quarter 1", "Lost ID card"
    public Guid? CarriedForwardToDemandId { get; set; }        // set on the old demand when its balance moves to a new session
    public uint RowVersion { get; set; }                       // optimistic concurrency (xmin)
}

/// <summary>Money actually received (cash counter or verified online). Immutable once Success.</summary>
public class FeePayment : TenantEntity, IImmutableFinancialRecord
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public PaymentMode Mode { get; set; }
    public PaymentStatus Status { get; set; }
    public DateTime PaidAt { get; set; }
    public string? InstrumentNumber { get; set; }              // cheque/UTR/UPI ref
    public string? BankName { get; set; }
    public Guid? PaymentTransactionId { get; set; }            // set for gateway payments
    public Guid? CollectedByUserId { get; set; }               // cashier
    public Guid? CashierCollectionId { get; set; }
    public string IdempotencyKey { get; set; } = null!;        // unique: blocks double-submit
    public Guid? ReversalOfPaymentId { get; set; }
    public string? Remarks { get; set; }
    public ICollection<FeePaymentAllocation> Allocations { get; set; } = new List<FeePaymentAllocation>();
}

/// <summary>How a payment was split across demands (supports partial and multi-installment pay).</summary>
public class FeePaymentAllocation : TenantEntity, IImmutableFinancialRecord
{
    public Guid FeePaymentId { get; set; }
    public FeePayment FeePayment { get; set; } = null!;
    public Guid FeeDemandId { get; set; }
    public FeeDemand FeeDemand { get; set; } = null!;
    public decimal Amount { get; set; }
}

/// <summary>Gateway order/attempt. Created server-side before checkout opens.</summary>
public class PaymentTransaction : TenantEntity
{
    public Guid StudentId { get; set; }
    public Guid InitiatedByUserId { get; set; }
    public PaymentGateway Gateway { get; set; }
    public string GatewayOrderId { get; set; } = null!;
    public string? GatewayPaymentId { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public PaymentStatus Status { get; set; } = PaymentStatus.Initiated;
    public string DemandIdsJson { get; set; } = "[]";          // demands this order is meant to settle
    public string? FailureReason { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public int AttemptCount { get; set; }
    public uint RowVersion { get; set; }
    public string MerchantOrderRef { get; set; } = null!;     // our reference sent to the gateway (unique per school)
    public string? GatewaySessionId { get; set; }             // Cashfree payment_session_id (not secret; opens checkout)
    public bool IsTestMode { get; set; }
    public decimal? CapturedAmount { get; set; }              // what the gateway says was paid
    public Guid? FeePaymentId { get; set; }
    public Guid? ReceiptId { get; set; }
    public string? SettledVia { get; set; }                   // verify | webhook | status-check
    public bool NeedsReview { get; set; }                     // e.g. paid for dues already settled: advance kept, refund review
    public string? ReviewNote { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? CheckoutTokenHash { get; set; }            // one-time link to the hosted checkout page
    public DateTime? CheckoutTokenExpiresAt { get; set; }
    public DateTime? LastCheckedAt { get; set; }
}

/// <summary>Raw webhook event. Unique (Gateway, EventId) gives webhook idempotency.</summary>
public class PaymentGatewayEvent : BaseEntity
{
    public Guid? SchoolId { get; set; }
    public PaymentGateway Gateway { get; set; }
    public string EventId { get; set; } = null!;
    public string EventType { get; set; } = null!;
    public string PayloadJson { get; set; } = null!;
    public bool SignatureValid { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? ProcessingError { get; set; }
}

/// <summary>Encrypted per-school gateway credentials; never returned to clients.</summary>
public class PaymentGatewayConfig : TenantEntity
{
    public PaymentGateway Gateway { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsDefault { get; set; }
    public bool IsTestMode { get; set; } = true;
    public string KeyId { get; set; } = null!;
    public string EncryptedSecret { get; set; } = null!;
    public string EncryptedWebhookSecret { get; set; } = null!;
    public string? SecretHint { get; set; }                   // last 4 characters, for the settings screen
    public DateTime? LastTestedAt { get; set; }
    public string? LastTestResult { get; set; }
}

public class FeeReceipt : TenantEntity, IImmutableFinancialRecord
{
    public string ReceiptNumber { get; set; } = null!;         // unique per school, gap-free sequence
    public Guid FeePaymentId { get; set; }
    public FeePayment FeePayment { get; set; } = null!;
    public Guid StudentId { get; set; }
    public DateTime IssuedAt { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string SnapshotJson { get; set; } = null!;          // frozen receipt content for reprints
    public Guid? PdfFileId { get; set; }
    public bool IsCancelled { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancellationReason { get; set; }
    public int DuplicatePrintCount { get; set; }
}

public class ReceiptSequence : TenantEntity
{
    public Guid AcademicSessionId { get; set; }
    public string Prefix { get; set; } = null!;
    public long NextValue { get; set; } = 1;
    public uint RowVersion { get; set; }
}

public class FeeDiscount : SoftDeletableTenantEntity        // reusable discount definitions
{
    public string Name { get; set; } = null!;
    public ConcessionKind Kind { get; set; }
    public DiscountType Type { get; set; }
    public decimal Value { get; set; }
    public string? ApplicableCategoryIdsJson { get; set; }
    public bool IsActive { get; set; } = true;
}

public class FeeConcession : TenantEntity                   // a discount granted to a student
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public Guid? FeeDiscountId { get; set; }
    public ConcessionKind Kind { get; set; }
    public DiscountType Type { get; set; }
    public decimal Value { get; set; }
    public Guid? FeeCategoryId { get; set; }
    public string Reason { get; set; } = null!;
    public Guid ApprovedBy { get; set; }
    public bool IsActive { get; set; } = true;
}

public class LateFeeRule : SoftDeletableTenantEntity
{
    public string Name { get; set; } = null!;
    public LateFeeType Type { get; set; }
    public decimal Value { get; set; }                         // amount, percent, or per-day amount
    public int GracePeriodDays { get; set; }
    public decimal? MaximumAmount { get; set; }
    public bool IsActive { get; set; } = true;
}

public class LateFeeExemption : TenantEntity
{
    public Guid StudentId { get; set; }
    public Guid? FeeDemandId { get; set; }
    public string Reason { get; set; } = null!;
    public Guid ApprovedBy { get; set; }
}

public class FeeRefund : TenantEntity
{
    public Guid StudentId { get; set; }
    public Guid FeePaymentId { get; set; }
    public FeePayment FeePayment { get; set; } = null!;
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public RefundReason Reason { get; set; }
    public string Notes { get; set; } = null!;
    public RefundStatus Status { get; set; } = RefundStatus.Requested;
    public Guid RequestedBy { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? GatewayRefundId { get; set; }
    public DateTime? CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public PaymentMode? RefundMode { get; set; }               // how the money went back (offline in Phase 9)
    public string? RefundReference { get; set; }               // cheque / UTR number
    public string? RejectionReason { get; set; }
    public Guid? RefundPaymentId { get; set; }                  // the negative FeePayment posted on completion
    public bool CancelDemands { get; set; }                     // leaver/deposit refunds: cancel the refunded demands
    public uint RowVersion { get; set; }
}

public class FeeAdjustment : TenantEntity, IImmutableFinancialRecord
{
    public Guid StudentId { get; set; }
    public Guid? FeeDemandId { get; set; }
    public decimal Amount { get; set; }                        // +debit / -credit
    public string CurrencyCode { get; set; } = "INR";
    public string Reason { get; set; } = null!;
    public Guid ApprovedBy { get; set; }
}

/// <summary>Append-only ledger. Balance = SUM(Debit) - SUM(Credit) per student.</summary>
public class StudentFeeLedger : TenantEntity, IImmutableFinancialRecord
{
    public Guid StudentId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public DateTime EntryDate { get; set; }
    public LedgerEntryType EntryType { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string ReferenceType { get; set; } = null!;         // FeeDemand | FeePayment | FeeRefund...
    public Guid ReferenceId { get; set; }
    public Guid? ReversalOfEntryId { get; set; }
    public string Narration { get; set; } = null!;
}

/// <summary>A cashier's shift: opening float, collections by mode, closing count.</summary>
public class CashierCollection : TenantEntity
{
    public Guid CashierUserId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal SystemCashTotal { get; set; }
    public decimal SystemNonCashTotal { get; set; }
    public decimal? DeclaredClosingCash { get; set; }
    public decimal? Variance { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public Guid? VerifiedBy { get; set; }
}

public class BankReconciliation : TenantEntity
{
    public PaymentGateway Gateway { get; set; }
    public DateOnly SettlementDate { get; set; }
    public string? SettlementId { get; set; }
    public string GatewayPaymentId { get; set; } = null!;
    public decimal GatewayAmount { get; set; }
    public decimal GatewayFee { get; set; }
    public decimal? SchoolRecordedAmount { get; set; }
    public Guid? FeePaymentId { get; set; }
    public ReconciliationStatus Status { get; set; }
    public string? Notes { get; set; }
    public string EntryType { get; set; } = "payment";       // payment | refund
    public decimal GatewayTax { get; set; }
    public Guid? ImportId { get; set; }
    public Guid? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

/// <summary>One uploaded gateway settlement report and how its rows matched.</summary>
public class ReconciliationImport : TenantEntity
{
    public PaymentGateway Gateway { get; set; }
    public string FileName { get; set; } = null!;
    public int Rows { get; set; }
    public int Matched { get; set; }
    public int Mismatched { get; set; }
    public int Unmatched { get; set; }
    public int Skipped { get; set; }
    public Guid ImportedBy { get; set; }
}

public class FeeAuditLog : TenantEntity
{
    public string Action { get; set; } = null!;                // RECEIPT_CANCELLED, REFUND_APPROVED...
    public string EntityType { get; set; } = null!;
    public Guid EntityId { get; set; }
    public Guid PerformedBy { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>Fee settlement when a student leaves: what was collected or waived, future demands cancelled, refunds requested.</summary>
public class StudentFeeSettlement : TenantEntity
{
    public Guid StudentId { get; set; }
    public DateOnly LeavingDate { get; set; }
    public decimal DuesOutstanding { get; set; }               // dues up to the leaving date at the time of settlement
    public decimal CancelledAmount { get; set; }               // unpaid demands due after the leaving date
    public decimal RefundRequested { get; set; }
    public string? Notes { get; set; }
    public Guid SettledBy { get; set; }
    public DateTime SettledAt { get; set; }
}
