using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Students;

/// <summary>
/// How a student entered the roster. Teacher-created students (form, roster import) are
/// Approved from the start; a registration-link signup starts Pending — the portal account
/// exists but stays locked (User.IsActive = false) until the teacher approves. Rejected
/// signups keep the status for audit on their soft-deleted row.
/// </summary>
public enum StudentRegistrationStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

/// <summary>
/// A shareable signup link ({PublicWebUrl}/join/{Token}) that lets students register
/// themselves into the center. The token is stored in the clear (like the QR pass) because
/// the teacher re-copies the link from the UI at any time; possession only reaches the
/// signup form — the created account stays locked until the teacher approves it.
/// </summary>
public class StudentRegistrationLink : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string Token { get; set; }
    /// <summary>Teacher-facing label, e.g. "Secondary 2 — evening group".</summary>
    public string? Name { get; set; }
    /// <summary>Preset grade: signups through this link get it and the form hides the field.</summary>
    public string? GradeLevel { get; set; }
    /// <summary>Preset group: approved signups are enrolled into it (capacity permitting).</summary>
    public Guid? GroupId { get; set; }
    /// <summary>Null = never expires.</summary>
    public DateTime? ExpiresAtUtc { get; set; }
    /// <summary>Null = unlimited signups.</summary>
    public int? MaxUses { get; set; }
    public int UsesCount { get; set; }
    /// <summary>Signups through this link skip the teacher-approval queue: the account is
    /// active (and enrolled into the preset group) immediately. For links shared in a
    /// controlled circle; the default keeps the approval gate.</summary>
    public bool AutoApprove { get; set; }
    /// <summary>Signups through this link become online-only students (see
    /// <see cref="Student.IsOnlineOnly"/>): no QR pass, materials locked until they pay online.
    /// Groups are still the lesson audience, so such a link always presets a group AND a
    /// payment plan — otherwise the approved student would see nothing and have nothing to pay.</summary>
    public bool IsOnlineOnly { get; set; }
    /// <summary>Preset payment plan: approved signups are subscribed to it. Required for
    /// online-only links; optional otherwise.</summary>
    public Guid? PaymentPlanId { get; set; }
    public bool IsRevoked { get; set; }
}
