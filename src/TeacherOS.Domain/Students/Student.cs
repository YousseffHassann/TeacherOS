using TeacherOS.Domain.Common;
using TeacherOS.Domain.Parents;

namespace TeacherOS.Domain.Students;

public class Student : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    /// <summary>Set when the student has a portal login.</summary>
    public Guid? UserId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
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
}
