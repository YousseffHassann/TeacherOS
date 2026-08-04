using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Tenancy;

public enum TenantType
{
    SoloTeacher = 1,
    Center = 2
}

public enum TenantApprovalStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

public class Tenant : AuditableEntity
{
    /// <summary>English center name — drives the <see cref="Slug"/> and the student email domain.</summary>
    public required string Name { get; set; }
    /// <summary>Arabic center name, for display. Nullable so pre-bilingual rows still load.</summary>
    public string? NameAr { get; set; }
    public required string Slug { get; set; }
    public TenantType Type { get; set; } = TenantType.SoloTeacher;
    public bool IsActive { get; set; } = true;
    public int MaxStudents { get; set; } = 200;
    public int MaxTeachers { get; set; } = 5;

    /// <summary>Self-registered centers start Pending; a platform admin approves them.</summary>
    public TenantApprovalStatus ApprovalStatus { get; set; } = TenantApprovalStatus.Pending;
    public DateTime? ApprovedAtUtc { get; set; }

    /// <summary>The platform subscription: this center may use TeacherOS until this moment
    /// (plus the grace window). Set to now + trial days at approval, extended by each platform
    /// payment. Null = never approved under the billing model → treated as expired.</summary>
    public DateTime? SubscribedUntilUtc { get; set; }

    /// <summary>This center's monthly platform fee in EGP. Null = the platform default.</summary>
    public decimal? MonthlyPriceEgp { get; set; }

    /// <summary>Green-API instance for this center's own WhatsApp number; the teacher
    /// links it by scanning a QR in Account settings. Null = channel off for the center
    /// (a server-level fallback instance may still apply).</summary>
    public string? WhatsAppIdInstance { get; set; }
    public string? WhatsAppApiToken { get; set; }
}
