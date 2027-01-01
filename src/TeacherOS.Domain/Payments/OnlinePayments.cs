using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Payments;

// Online (gateway) payments. Each center connects its OWN merchant account (Paymob, Kashier or both); a gateway-confirmed webhook (Phase B) creates exactly one PaymentTransaction so the
// existing balance/gating logic is reused. See docs/payments-online-integration.md.

public enum PaymentProvider
{
    Paymob = 1,
    Kashier = 2
}

public enum PaymentEnvironment
{
    Test = 1,
    Live = 2
}

public enum PaymentIntentStatus
{
    Pending = 1,
    Paid = 2,
    Failed = 3,
    Expired = 4,
    Refunded = 5
}

/// <summary>The method the payer used, normalized from the gateway callback's source data.</summary>
public enum OnlinePaymentMethod
{
    Card = 1,
    Wallet = 2,
    InstaPay = 3,
    Meeza = 4,
    /// <summary>Cash paid against a reference code at a kiosk outlet (Kashier: Basata).</summary>
    Kiosk = 5
}

/// <summary>What the webhook receiver decided about an inbound callback (audit + idempotency).</summary>
public enum PaymentEventOutcome
{
    Credited = 1,
    Duplicate = 2,
    IntentNotFound = 3,
    AmountMismatch = 4,
    CurrencyMismatch = 5,
    Pending = 6,
    Failed = 7,
    HmacRejected = 8,
    Refund = 9,
    Void = 10
}

/// <summary>
/// A center's own Paymob merchant credentials + configuration. The encrypted-at-rest analogue of
/// the plaintext <c>Tenant.WhatsApp*</c> columns: the secret/HMAC values are stored as ciphertext
/// (see <c>ISecretProtector</c>) and never returned to any UI. One row per (tenant, provider,
/// environment) so a center may keep a Test and a Live config side by side.
/// </summary>
public class PaymobAccount : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public PaymentProvider Provider { get; set; } = PaymentProvider.Paymob;
    public PaymentEnvironment Environment { get; set; } = PaymentEnvironment.Test;

    /// <summary>Online payments are offered only while this is true and credentials are present.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Non-secret, sent to the browser to open Unified Checkout (egy_pk_…).</summary>
    public string? PublicKey { get; set; }

    /// <summary>Ciphertext — the backend "Authorization: Token" secret key (egy_sk_…).</summary>
    public string? SecretKeyEncrypted { get; set; }

    /// <summary>Ciphertext — the webhook HMAC-SHA512 signing secret.</summary>
    public string? HmacSecretEncrypted { get; set; }

    /// <summary>Ciphertext of the HMAC secret being rotated out; accepted until the cutover moment
    /// so in-flight callbacks signed with either secret still verify (Phase B).</summary>
    public string? PreviousHmacSecretEncrypted { get; set; }
    public DateTime? PreviousHmacValidUntilUtc { get; set; }

    // Last-4 hints captured from the plaintext at save time, so status reads never decrypt.
    public string? SecretKeyLast4 { get; set; }
    public string? HmacSecretLast4 { get; set; }

    // One Paymob integration id per method (numeric, environment-specific).
    public int? CardIntegrationId { get; set; }
    public int? WalletIntegrationId { get; set; }
    public int? InstaPayIntegrationId { get; set; }
    public int? MeezaIntegrationId { get; set; }

    /// <summary>Opaque, unguessable segment embedded in the notification_url — defense-in-depth on
    /// top of HMAC (which is the real authenticator).</summary>
    public Guid WebhookRouteToken { get; set; } = Guid.NewGuid();

    public DateTime? LastValidatedAtUtc { get; set; }
    public string? LastValidationResult { get; set; }
}

/// <summary>
/// A center's own Kashier merchant credentials, one row per (tenant, environment). Same rules as
/// <see cref="PaymobAccount"/>: both keys are ciphertext and are never returned to any UI.
/// </summary>
public class KashierAccount : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public PaymentEnvironment Environment { get; set; } = PaymentEnvironment.Test;

    /// <summary>Online payments are offered only while this is true and credentials are present.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>The Kashier merchant id (MID-…). Not a secret.</summary>
    public string? MerchantId { get; set; }

    /// <summary>Ciphertext — the "Authorization" secret key that opens payment sessions.</summary>
    public string? SecretKeyEncrypted { get; set; }

    /// <summary>Ciphertext — the Payment API Key, which signs orders AND verifies webhooks.</summary>
    public string? ApiKeyEncrypted { get; set; }

    // Last-4 hints captured from the plaintext at save time, so status reads never decrypt.
    public string? SecretKeyLast4 { get; set; }
    public string? ApiKeyLast4 { get; set; }

    // Which methods this center offers. Kashier enables each one per merchant.
    public bool CardEnabled { get; set; }
    public bool WalletEnabled { get; set; }
    public bool KioskEnabled { get; set; }
}

/// <summary>
/// The server-authoritative pending order, persisted BEFORE the payer is redirected to checkout.
/// Its <see cref="IntendedAmountCents"/> is the only amount the webhook trusts (anti-tampering);
/// <see cref="SpecialReference"/> is the unguessable correlation key echoed back by Paymob.
/// </summary>
public class PaymentIntent : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? StudentSubscriptionId { get; set; }
    /// <summary>Set when the payer is buying one lesson rather than settling tuition: the credit
    /// enrolls the student in it and stays out of the tuition balance.</summary>
    public Guid? LessonId { get; set; }

    /// <summary>Sent to Paymob as special_reference, returned as order.merchant_order_id. A fresh v4
    /// Guid ("N"). NOTE: this field is NOT part of Paymob's HMAC-signed set — the webhook must also
    /// bind on the signed order.id (<see cref="GatewayOrderId"/>).</summary>
    public required string SpecialReference { get; set; }

    /// <summary>The intention id from Paymob's 201 response.</summary>
    public string? GatewayIntentionId { get; set; }
    /// <summary>intention_order_id / obj.order.id — the SIGNED correlation key the webhook binds to.</summary>
    public string? GatewayOrderId { get; set; }

    public decimal Amount { get; set; }
    /// <summary>Authoritative amount in minor units (EGP piastres). Reconciled against the callback.</summary>
    public long IntendedAmountCents { get; set; }
    public string CurrencyCode { get; set; } = "EGP";

    public PaymentProvider Provider { get; set; } = PaymentProvider.Paymob;
    public PaymentEnvironment Environment { get; set; } = PaymentEnvironment.Test;
    public PaymentIntentStatus Status { get; set; } = PaymentIntentStatus.Pending;
    public OnlinePaymentMethod? Method { get; set; }

    /// <summary>client_secret is one-hour / one-time; drives the "can't start a new checkout" sweep
    /// (distinct from whether the payment can still settle — see the reconciliation design).</summary>
    public DateTime? ClientSecretExpiresAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public string? FailureReason { get; set; }

    /// <summary>Kiosk payments only: the reference code the payer takes to the outlet.</summary>
    public string? KioskCode { get; set; }
    /// <summary>When the outlet stops accepting <see cref="KioskCode"/>; null when the gateway
    /// did not say (or said something already in the past).</summary>
    public DateTime? KioskCodeExpiresAtUtc { get; set; }

    /// <summary>When the gateway was last asked about this intent — spreads the reconciliation
    /// job's bounded batches fairly over everything still pending.</summary>
    public DateTime? LastInquiryAtUtc { get; set; }

    /// <summary>Back-pointer set when a verified webhook credits this intent (Phase B).</summary>
    public Guid? PaymentTransactionId { get; set; }
}

/// <summary>
/// Immutable inbound-callback dedupe + audit ledger. The unique (Provider, GatewayTransactionId)
/// makes a duplicate/retried delivery collide instead of double-crediting. Stores only a payload
/// HASH and extracted scalar flags — never the raw body (which carries billing PII + masked PAN).
/// </summary>
public class PaymentGatewayEvent : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid? PaymentIntentId { get; set; }

    public PaymentProvider Provider { get; set; } = PaymentProvider.Paymob;

    /// <summary>obj.id — the dedupe key.</summary>
    public required string GatewayTransactionId { get; set; }
    public string? GatewayOrderId { get; set; }
    public string? RawType { get; set; }

    /// <summary>SHA-256 hex of the raw body — the hash, never the body itself.</summary>
    public string? PayloadHash { get; set; }

    public bool HmacValid { get; set; }
    public bool Success { get; set; }
    public bool Pending { get; set; }
    public bool IsRefunded { get; set; }
    public bool IsVoided { get; set; }
    public long AmountCents { get; set; }
    public string? CurrencyCode { get; set; }

    public PaymentEventOutcome Outcome { get; set; }
    public Guid? ResultingPaymentTransactionId { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
}
