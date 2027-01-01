using TeacherOS.Domain.Payments;

namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Decrypted, in-memory merchant credentials for ONE tenant's gateway account. Never persisted,
/// never logged, never serialized to a client — produced by <see cref="IPaymentGatewayCredentialProvider"/>
/// and passed into every gateway call so the port stays provider-agnostic and reaches into no storage.
/// For Kashier, <c>PublicKey</c> is the merchant id and <c>HmacSecret</c> the Payment API Key.
/// </summary>
public sealed record PaymentGatewayCredentials(
    PaymentProvider Provider,
    PaymentEnvironment Environment,
    string SecretKey,
    string PublicKey,
    string HmacSecret,
    string? PreviousHmacSecret,
    DateTime? PreviousHmacValidUntilUtc,
    IReadOnlyCollection<int> IntegrationIds,
    string? ApiKey);

public sealed record PaymentBillingData(string FirstName, string LastName, string Email, string PhoneNumber);

public sealed record CreatePaymentIntentRequest(
    long AmountCents,
    string CurrencyCode,
    string SpecialReference,
    string ItemName,
    PaymentBillingData Billing,
    IReadOnlyCollection<int> PaymentMethodIntegrationIds,
    string NotificationUrl,
    string RedirectionUrl,
    IReadOnlyDictionary<string, string>? Extras,
    // Used by gateways that select methods by name rather than by integration id (Kashier).
    IReadOnlyCollection<OnlinePaymentMethod>? AllowedMethods = null,
    DateTime? ExpiresAtUtc = null);

public sealed record CreatePaymentIntentResult(
    string CheckoutUrl,
    string ClientSecret,
    string GatewayIntentionId,
    string? GatewayOrderId);

public enum GatewayCallbackKind { Payment = 1, Refund = 2, Void = 3, PartialRefund = 4 }

/// <summary>Normalized, provider-neutral view of a verified processed callback. All Paymob field
/// names/ordering stay inside the adapter; the webhook orchestration reasons only about this.</summary>
public sealed record GatewayCallbackResult(
    GatewayCallbackKind Kind,
    string GatewayTransactionId,
    string GatewayOrderId,
    string SpecialReference,
    long AmountCents,
    string CurrencyCode,
    int IntegrationId,
    bool Success,
    bool Pending,
    bool IsRefunded,
    bool IsVoided,
    bool IsAuth,
    bool IsCapture,
    bool IsStandalonePayment,
    string? SourceType,
    string? SourceSubType);

public sealed record RefundRequest(string GatewayTransactionId, long AmountCents);
public sealed record RefundResult(bool Accepted, string? GatewayRefundId, string? FailureReason);

/// <summary>Thrown when a gateway HTTP call fails — surfaced to the payer rather than swallowed
/// (unlike the best-effort WhatsApp sender): a payer must never see a silent success.</summary>
public sealed class PaymentGatewayException(string message) : Exception(message);

/// <summary>
/// Provider-agnostic payment gateway, implemented by Paymob and by Kashier
/// (<see cref="IKashierGateway"/>). Every method takes the
/// tenant's <see cref="PaymentGatewayCredentials"/> explicitly — the port never reads global config
/// or storage, so one tenant can never transact on another's account.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Registers a payment intention with the gateway and returns the hosted-checkout URL.</summary>
    Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(
        CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default);

    /// <summary>Cheap, PRE-TRUST extraction of the merchant reference (special_reference) from a raw
    /// callback body, used only to locate the intent+tenant before the signature is verified.</summary>
    string? ReadCallbackReference(string rawBody);

    /// <summary>Verifies the callback signature with the tenant's HMAC secret and, only if valid,
    /// returns the normalized result. Returns null on ANY signature/shape failure (fail closed).</summary>
    GatewayCallbackResult? VerifyAndParseCallback(string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials);

    Task<RefundResult> RefundAsync(RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default);
}

public sealed record CreateKioskCodeRequest(
    long AmountCents,
    string CurrencyCode,
    string SpecialReference,
    // The payer's Egyptian mobile in national form (01XXXXXXXXX).
    string MobileNumber,
    string NotificationUrl,
    string RedirectionUrl);

public sealed record KioskCodeResult(string Code, DateTime? ExpiresAtUtc, string? GatewayOrderId);

/// <summary>
/// Kashier: the common port, plus the two things only it offers — a cash reference code the payer
/// takes to a kiosk, and a documented "was this order paid?" lookup for missed webhooks.
/// </summary>
public interface IKashierGateway : IPaymentGateway
{
    /// <summary>Generates a kiosk reference code. A returned code means "ready to be paid", never "paid".</summary>
    Task<KioskCodeResult> CreateKioskCodeAsync(
        CreateKioskCodeRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default);

    /// <summary>Asks the gateway about one of our references. Returns the successful payment, or
    /// null when the gateway has no completed payment for it (yet).</summary>
    Task<GatewayCallbackResult?> FindCompletedPaymentAsync(
        string specialReference, PaymentGatewayCredentials credentials, CancellationToken ct = default);
}

/// <summary>
/// Resolves and decrypts a tenant's gateway credentials. The webhook path uses
/// <see cref="GetForTenantAsync"/> (which must bypass the tenant query filter, since the
/// unauthenticated callback carries no principal); the checkout path uses the current tenant.
/// Returns null when the tenant has no enabled, fully-configured account for the environment.
/// </summary>
public interface IPaymentGatewayCredentialProvider
{
    Task<PaymentGatewayCredentials?> GetForCurrentTenantAsync(PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default);
    Task<PaymentGatewayCredentials?> GetForTenantAsync(Guid tenantId, PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default);
}
