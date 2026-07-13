using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Payments;

public enum BillingCycle
{
    Monthly = 1,
    Quarterly = 2,
    OneTime = 3,
    /// <summary>Paid per attended session (الحصة) — gated like Monthly: any payment
    /// in the last month keeps the student current.</summary>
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
    public DateTime StartDateUtc { get; set; }
    public DateTime? EndDateUtc { get; set; }
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;

    public Student? Student { get; set; }
    public PaymentPlan? Plan { get; set; }
    public ICollection<PaymentTransaction> Transactions { get; set; } = new List<PaymentTransaction>();
}

public class PaymentTransaction : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? StudentSubscriptionId { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "EGP";
    public DateTime PaymentDateUtc { get; set; }
    public string? PaymentMethod { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? Notes { get; set; }

    public Student? Student { get; set; }
}
