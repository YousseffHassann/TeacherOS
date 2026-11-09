using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Payments;

public enum BillingCycle
{
    Monthly = 1,
    Quarterly = 2,
    OneTime = 3,
    /// <summary>Paid per attended session (الحصة) — the QR pass is suspended while
    /// attended sessions are unpaid, and lapses after a month of payment silence.</summary>
    PerSession = 4
}

public class PaymentPlan : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "EGP";
    public BillingCycle BillingCycle { get; set; } = BillingCycle.Monthly;
    public bool IsDeleted { get; set; }
}

public enum SubscriptionStatus
{
    Active = 1,
    Paused = 2,
    Ended = 3
}

/// <summary>A student's enrollment into a payment plan; dues accrue per billing period.</summary>
public class StudentSubscription : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid PaymentPlanId { get; set; }

    /// <summary>Scopes a per-session (الحصة) plan to one group: only that group's
    /// attended sessions accrue charges. Null bills every attended session
    /// center-wide, and is ignored by time-based cycles.</summary>
    public Guid? GroupId { get; set; }

    public DateTime StartDateUtc { get; set; }
    public DateTime? EndDateUtc { get; set; }
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;

    public Student? Student { get; set; }
    public PaymentPlan? Plan { get; set; }
    public Group? Group { get; set; }
    public ICollection<PaymentTransaction> Transactions { get; set; } = new List<PaymentTransaction>();
}

public class PaymentTransaction : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? StudentSubscriptionId { get; set; }
    /// <summary>A payment for one lesson bought on its own. Such rows are revenue, but never
    /// settle tuition: balances and the paid-through window skip them.</summary>
    public Guid? LessonId { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "EGP";
    public DateTime PaymentDateUtc { get; set; }
    public string? PaymentMethod { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? Notes { get; set; }

    // --- Online (gateway) payments. Null for offline/cash rows, which keep all current semantics. ---
    /// <summary>The intent that produced this row (Phase B). A filtered-unique index over
    /// credit rows (Amount &gt; 0) enforces at-most-one credit per intent.</summary>
    public Guid? PaymentIntentId { get; set; }
    /// <summary>Paymob obj.id — the hard idempotency key; filtered-unique so a duplicate webhook
    /// collides on the constraint instead of double-crediting.</summary>
    public string? GatewayTransactionId { get; set; }

    public Student? Student { get; set; }
    public TeacherOS.Domain.Lessons.Lesson? Lesson { get; set; }
}
