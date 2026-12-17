using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payments;

// ---------------- Gateway abstraction (implemented in Infrastructure) ----------------

/// <summary>Decrypted credentials, only ever held in memory on the server.</summary>
public sealed record GatewayCredentials(string KeyId, string Secret, string WebhookSecret, bool TestMode, bool UseSimulator);

public sealed record CreateGatewayOrder(string MerchantRef, decimal Amount, string Currency, string Description, string CustomerId, string CustomerName,
    string? CustomerEmail, string CustomerPhone, string? ReturnUrl, string? NotifyUrl, IReadOnlyDictionary<string, string> Notes);

/// <summary>GatewayOrderId: Razorpay order id (order_…) or, for Cashfree, our order_id. SessionId: Cashfree payment_session_id.</summary>
public sealed record GatewayOrder(string GatewayOrderId, string? SessionId);

public enum GatewayPaymentState { Pending, Captured, Failed }

public sealed record GatewayPaymentStatus(GatewayPaymentState State, string? PaymentId, decimal? Amount, string? Message);

public enum GatewayRefundState { Pending, Processed, Failed }

public sealed record GatewayRefund(string RefundId, GatewayRefundState State, decimal Amount, string? Message);

public enum WebhookKind { PaymentCaptured, PaymentFailed, RefundProcessed, RefundFailed, Other }

public sealed record WebhookEvent(bool SignatureValid, string EventId, string EventType, WebhookKind Kind, string? OrderId, string? PaymentId, decimal? Amount,
    string? RefundId, string? Message);

public sealed class GatewayException(string message) : Exception(message);

public interface IPaymentGateway
{
    PaymentGateway Kind { get; }
    Task<GatewayOrder> CreateOrderAsync(GatewayCredentials c, CreateGatewayOrder order, CancellationToken ct);
    /// <summary>Current state of the order's payment (captures an authorised Razorpay payment).</summary>
    Task<GatewayPaymentStatus> GetPaymentAsync(GatewayCredentials c, string gatewayOrderId, string? paymentId, CancellationToken ct);
    /// <summary>Razorpay checkout signature; Cashfree has none (the server fetches the status instead).</summary>
    bool VerifyCheckoutSignature(GatewayCredentials c, string gatewayOrderId, string paymentId, string signature);
    WebhookEvent ParseWebhook(GatewayCredentials c, string rawBody, IReadOnlyDictionary<string, string> headers);
    Task<GatewayRefund> RefundAsync(GatewayCredentials c, string gatewayOrderId, string paymentId, decimal amount, string refundRef, string note, CancellationToken ct);
    Task<GatewayRefund> GetRefundAsync(GatewayCredentials c, string gatewayOrderId, string paymentId, string refundId, CancellationToken ct);
    /// <summary>Checks the keys with a harmless authenticated call. Throws GatewayException with the reason if they don't work.</summary>
    Task TestAsync(GatewayCredentials c, CancellationToken ct);
}

/// <summary>Encrypts gateway secrets at rest (ASP.NET Data Protection; keys outside the database).</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string cipher);
}

/// <summary>Development-only gateway simulator controls (null in production).</summary>
public interface IGatewaySimulator
{
    /// <summary>Completes the order as the customer would: returns the gateway payment id and (Razorpay) the checkout signature.</summary>
    (string PaymentId, string? Signature) Complete(PaymentGateway gateway, GatewayCredentials c, string gatewayOrderId, bool success);
    /// <summary>The webhook body and headers the gateway would send for that payment, correctly signed.</summary>
    (string Body, Dictionary<string, string> Headers) Webhook(PaymentGateway gateway, GatewayCredentials c, string gatewayOrderId, string paymentId, bool success);
}

/// <summary>The documented signature schemes, with constant-time comparison.</summary>
public static class GatewaySignatures
{
    public static string HmacHex(string key, string message) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(message)));

    public static string HmacBase64(string key, string message) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(message)));

    public static bool Same(string? a, string? b) =>
        a is not null && b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a.Trim()), Encoding.UTF8.GetBytes(b.Trim()));

    /// <summary>Razorpay checkout: HMAC-SHA256(order_id + "|" + payment_id, key secret), hex. Use the order id stored on the server.</summary>
    public static string RazorpayPayment(string orderId, string paymentId, string keySecret) => HmacHex(keySecret, $"{orderId}|{paymentId}");

    /// <summary>Razorpay webhook: HMAC-SHA256(raw body, webhook secret), hex, in X-Razorpay-Signature.</summary>
    public static string RazorpayWebhook(string rawBody, string webhookSecret) => HmacHex(webhookSecret, rawBody);

    /// <summary>Cashfree webhook: base64(HMAC-SHA256(x-webhook-timestamp + raw body, client secret)), in x-webhook-signature.</summary>
    public static string CashfreeWebhook(string timestamp, string rawBody, string clientSecret) => HmacBase64(clientSecret, timestamp + rawBody);
}

// ---------------- Settings ----------------

public sealed record GatewayConfigView(PaymentGateway Gateway, bool Configured, bool IsEnabled, bool IsDefault, bool IsTestMode, string? KeyId, string? SecretHint,
    bool HasWebhookSecret, string WebhookUrl, DateTime? LastTestedAt, string? LastTestResult, bool IsSimulator);

public sealed record SaveGatewayConfigRequest(bool IsEnabled, bool IsDefault, bool IsTestMode, string KeyId, string? Secret, string? WebhookSecret);

public sealed class SaveGatewayConfigValidator : AbstractValidator<SaveGatewayConfigRequest>
{
    public SaveGatewayConfigValidator()
    {
        RuleFor(x => x.KeyId).NotEmpty().MaximumLength(100).Matches("^[A-Za-z0-9_\\-]+$").WithMessage("The key / app ID has letters, digits, '_' or '-' only.");
        RuleFor(x => x.Secret).MaximumLength(200);
        RuleFor(x => x.WebhookSecret).MaximumLength(200);
    }
}

// ---------------- Parent checkout ----------------

public sealed record PayOptions(bool Enabled, PaymentGateway? Gateway, bool TestMode, bool CanPay, string? Reason, decimal Outstanding, decimal Overdue,
    IReadOnlyList<PayableGroup> Groups, IReadOnlyList<MyTransaction> Recent);

/// <summary>Dues grouped by installment for choosing what to pay.</summary>
public sealed record PayableGroup(string Key, string Title, DateOnly DueDate, decimal Amount, bool IsOverdue, IReadOnlyList<Guid> DemandIds, bool SuggestedByDefault);

public sealed record CreateOrderRequest(Guid StudentId, IReadOnlyList<Guid>? DemandIds);

public sealed record CheckoutStart(Guid TransactionId, PaymentGateway Gateway, decimal Amount, string CheckoutUrl, DateTime ExpiresAt, bool TestMode);

public sealed record VerifyRequest(Guid TransactionId, string? PaymentId, string? OrderId, string? Signature);

public sealed record TransactionResult(Guid TransactionId, PaymentStatus Status, decimal Amount, Guid? ReceiptId, string? ReceiptNumber, string? Message, bool NeedsReview);

public sealed record MyTransaction(Guid Id, DateTime CreatedAt, decimal Amount, PaymentGateway Gateway, PaymentStatus Status, string? ReceiptNumber, Guid? ReceiptId, string? Message);

/// <summary>What the hosted checkout page needs (no secrets: Razorpay key id and Cashfree session id are public by design).</summary>
public sealed record HostedCheckout(Guid TransactionId, PaymentGateway Gateway, string SchoolName, string StudentName, string Description, decimal Amount,
    string PublicKey, string GatewayOrderId, string? SessionId, bool TestMode, bool Simulator, string PayerName, string? PayerEmail, string? PayerPhone,
    PaymentStatus Status, string? ReceiptNumber, string? Message, bool Expired);

// ---------------- Office ----------------

public sealed record TransactionListItem(Guid Id, DateTime CreatedAt, Guid StudentId, string StudentName, string AdmissionNumber, string? ClassLabel, PaymentGateway Gateway,
    string MerchantOrderRef, string GatewayOrderId, string? GatewayPaymentId, decimal Amount, decimal? CapturedAmount, PaymentStatus Status, string? SettledVia,
    string? ReceiptNumber, Guid? ReceiptId, string? FailureReason, bool NeedsReview, string? ReviewNote, decimal Unallocated, bool IsTestMode, string? InitiatedBy);

public sealed record TransactionQuery
{
    public PaymentStatus? Status { get; init; }
    public bool? NeedsReview { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed record ReviewRequest(string Action, string Note);   // Action: apply | refund | dismiss

public sealed class ReviewValidator : AbstractValidator<ReviewRequest>
{
    public ReviewValidator()
    {
        RuleFor(x => x.Action).Must(a => a is "apply" or "refund" or "dismiss").WithMessage("Choose apply, refund or dismiss.");
        RuleFor(x => x.Note).NotEmpty().MaximumLength(300);
    }
}

public sealed record OnlineSummary(decimal TodayOnline, int TodayOnlineCount, decimal MonthOnline, int PendingCount, int FailedToday, int NeedsReview,
    int ReconMismatches, int AwaitingSettlement, bool GatewayEnabled);

// ---------------- Reconciliation ----------------

public sealed record ReconRow(Guid Id, PaymentGateway Gateway, string EntryType, DateOnly SettlementDate, string? SettlementId, string GatewayPaymentId, decimal GatewayAmount,
    decimal GatewayFee, decimal GatewayTax, decimal? SchoolRecordedAmount, string? ReceiptNumber, string? StudentName, ReconciliationStatus Status, string? Notes,
    string? ResolvedBy, DateTime? ResolvedAt);

public sealed record ReconImportResult(Guid ImportId, int Rows, int Matched, int Mismatched, int Unmatched, int Skipped, IReadOnlyList<string> Problems);

public sealed record ReconSummary(int Matched, int Mismatched, int Unmatched, int Resolved, decimal SettledAmount, decimal Fees, decimal Taxes,
    IReadOnlyList<AwaitingSettlement> Awaiting, IReadOnlyList<ImportView> Imports);

public sealed record AwaitingSettlement(Guid TransactionId, DateTime PaidAt, string GatewayPaymentId, PaymentGateway Gateway, decimal Amount, string? ReceiptNumber, string StudentName);

public sealed record ImportView(Guid Id, DateTime ImportedAt, PaymentGateway Gateway, string FileName, int Rows, int Matched, int Mismatched, int Unmatched, string? ImportedBy);
