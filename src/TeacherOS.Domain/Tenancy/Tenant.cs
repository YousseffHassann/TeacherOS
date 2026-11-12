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

/// <summary>
/// Which WhatsApp gateway carries this center's messages. Per-center (not server-wide) so a
/// single pilot account can be moved to NexusWa while every other center keeps the classic
/// path untouched. Null behaves exactly like <see cref="WaPilot"/>: the classic WaPilot
/// sender.
/// </summary>
public enum TenantWhatsAppGateway
{
    WaPilot = 1,
    NexusWa = 2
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
    public int MaxStudents { get; set; } = 10000;
    public int MaxTeachers { get; set; } = 5;

    /// <summary>Self-registered centers start Pending; a platform admin approves them.</summary>
    public TenantApprovalStatus ApprovalStatus { get; set; } = TenantApprovalStatus.Pending;
    public DateTime? ApprovedAtUtc { get; set; }

    /// <summary>The platform subscription: this center may use TeacherOS until this moment
    /// (plus the grace window). Set to now + trial days at approval, extended by each platform
    /// payment. Null = never approved under the billing model → treated as expired.</summary>
    public DateTime? SubscribedUntilUtc { get; set; }

    /// <summary>What this center pays per billable student per month, in EGP — the monthly
    /// platform fee is this × the center's billable students (active, approved, not deleted).
    /// Set by a platform admin; null = the platform default.</summary>
    public decimal? PricePerStudentEgp { get; set; }

    /// <summary>WaPilot instance for this center's own WhatsApp number; the teacher
    /// links it by scanning a QR in Account settings. Null = channel off for the center
    /// (a server-level fallback instance may still apply).</summary>
    public string? WhatsAppIdInstance { get; set; }
    public string? WhatsAppApiToken { get; set; }

    /// <summary>Pilot flag for the NexusWa gateway evaluation. Null (the default) = the
    /// classic WaPilot path, byte for byte. Deliberately separate from the WaPilot columns
    /// above so flipping a center back restores its previous link untouched.</summary>
    public TenantWhatsAppGateway? WhatsAppGateway { get; set; }

    /// <summary>NexusWa instance id for this center's linked number. Server-created (the
    /// NexusWa tenant API key lives in server configuration, never per center); null =
    /// not linked. Kept apart from <see cref="WhatsAppIdInstance"/> — the two gateways
    /// must not share state.</summary>
    public string? NexusWaInstanceId { get; set; }

    /// <summary>The teacher's own logo, printed next to the center name on every student QR
    /// card. A private-storage path (random name under the storage root), never a public
    /// URL; null = no logo, the cards carry the center name alone.</summary>
    public string? LogoStoragePath { get; set; }

    /// <summary>Trusted content type of <see cref="LogoStoragePath"/>, derived from the
    /// validated extension at upload — never the client's header.</summary>
    public string? LogoContentType { get; set; }

    /// <summary>The center's accent colour as "#rrggbb", worn by the student and parent portals
    /// (buttons, active links, generated lesson covers). Null = the Muthabr default blue.</summary>
    public string? BrandAccentColor { get; set; }

    /// <summary>A short line under the center name on the portal home ("Physics for Thanawya
    /// Amma — since 2015"). Bilingual like the name; null hides the line.</summary>
    public string? BrandTagline { get; set; }
    public string? BrandTaglineAr { get; set; }

    /// <summary>Whether this center may broadcast live lessons through the protected
    /// streaming provider. Off = YouTube links only. Set by a platform admin, because the
    /// provider bills the platform's account for every minute this center's students watch.</summary>
    public bool ProtectedLiveEnabled { get; set; }

    /// <summary>When on, every Friday afternoon (Cairo time) the parents of each student with
    /// new results that week get the weekly progress report from the mastery map.</summary>
    public bool WeeklyParentReportsEnabled { get; set; }
    /// <summary>"ar" or "en": the language of the automatic weekly report.</summary>
    public string ParentReportLanguage { get; set; } = "ar";
}
