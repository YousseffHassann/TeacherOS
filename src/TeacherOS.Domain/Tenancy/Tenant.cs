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
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public TenantType Type { get; set; } = TenantType.SoloTeacher;
    public bool IsActive { get; set; } = true;
    public int MaxStudents { get; set; } = 200;
    public int MaxTeachers { get; set; } = 5;

    /// <summary>Self-registered centers start Pending; a platform admin approves them.</summary>
    public TenantApprovalStatus ApprovalStatus { get; set; } = TenantApprovalStatus.Pending;
    public DateTime? ApprovedAtUtc { get; set; }
}
