using TeacherOS.Domain.Common;
using TeacherOS.Domain.Parents;

namespace TeacherOS.Domain.Students;

public class Student : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    /// <summary>Set when the student has a portal login.</summary>
    public Guid? UserId { get; set; }
    /// <summary>English (Latin) names — the primary/display names and the basis for the
    /// auto-generated login email. Kept required for every student.</summary>
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    /// <summary>Arabic names. Nullable so legacy rows load, but required for new students
    /// via the create/update validators.</summary>
    public string? FirstNameAr { get; set; }
    public string? LastNameAr { get; set; }
    public string? GradeLevel { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public string? PhoneNumber { get; set; }
    public DateTime EnrollmentDateUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public string? Notes { get; set; }
    public string? ExternalCode { get; set; }

    public ICollection<StudentParent> Parents { get; set; } = new List<StudentParent>();
    public ICollection<StudentQrCode> QrCodes { get; set; } = new List<StudentQrCode>();

    public string FullName => $"{FirstName} {LastName}";
    public string FullNameAr => $"{FirstNameAr} {LastNameAr}".Trim();
}
