using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Tenancy;

public enum PlatformPaymentMethod
{
    /// <summary>Paid outside the app (InstaPay/wallet/bank); a platform admin recorded it.</summary>
    Manual = 1,
    /// <summary>Paid online through the platform's own Paymob merchant account.</summary>
    Paymob = 2
}

public enum PlatformPaymentStatus
{
    Pending = 1,
    Paid = 2,
    Failed = 3
}

/// <summary>
/// One payment of the monthly TeacherOS fee by a center. Manual rows are born Paid (the admin
/// records money already received); Paymob rows are born Pending and marked Paid only by the
/// HMAC-verified webhook. Tenant-owned so a center can list its own history, while the platform
/// admin's scope bypass sees every center's.
/// </summary>
public class PlatformPayment : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }

    public PlatformPaymentMethod Method { get; set; }
    public PlatformPaymentStatus Status { get; set; } = PlatformPaymentStatus.Pending;

    public decimal Amount { get; set; }
    /// <summary>Authoritative amount in minor units (EGP piastres) — what the webhook reconciles
    /// against, mirroring <see cref="Payments.PaymentIntent.IntendedAmountCents"/>.</summary>
    public long AmountCents { get; set; }
    public string CurrencyCode { get; set; } = "EGP";

    /// <summary>How many months this payment buys.</summary>
    public int Months { get; set; } = 1;

    /// <summary>Billable students when the fee was computed, with the per-student price that
    /// applied — a snapshot, so history still explains the amount after the roster changes.
    /// Null on rows from the flat-price era.</summary>
    public int? StudentCount { get; set; }
    public decimal? PricePerStudent { get; set; }

    /// <summary>Free text on manual rows ("InstaPay 12/3", receipt no., …).</summary>
    public string? Note { get; set; }
    /// <summary>The platform admin who recorded a manual payment.</summary>
    public Guid? RecordedByUserId { get; set; }

    // Paymob correlation — same trust model as the student checkout: SpecialReference locates
    // the row pre-trust, the SIGNED order id binds the callback, the transaction id dedupes.
    public string? SpecialReference { get; set; }
    public string? GatewayIntentionId { get; set; }
    public string? GatewayOrderId { get; set; }
    public string? GatewayTransactionId { get; set; }

    public DateTime? PaidAtUtc { get; set; }
    /// <summary>The tenant's <see cref="Tenant.SubscribedUntilUtc"/> AFTER this payment applied.</summary>
    public DateTime? PaidUntilUtc { get; set; }
    public string? FailureReason { get; set; }
}
