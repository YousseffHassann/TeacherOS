using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Parents;

public class Parent : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    /// <summary>Set when the parent has a portal login.</summary>
    public Guid? UserId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public string? PreferredContactMethod { get; set; }
    public string? Notes { get; set; }
    public bool IsDeleted { get; set; }

    public ICollection<StudentParent> Children { get; set; } = new List<StudentParent>();

    public string FullName => $"{FirstName} {LastName}";
}

public enum RelationshipType
{
    Father = 1,
    Mother = 2,
    Guardian = 3,
    Other = 4
}

public class StudentParent : BaseEntity, ITenantOwned
{
    /// <summary>Denormalized from the linked student so the global tenant query filter covers this
    /// join — it is load-bearing for payment authorization. Set at creation from the student's tenant.</summary>
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid ParentId { get; set; }
    public RelationshipType RelationshipType { get; set; } = RelationshipType.Guardian;
    public bool IsPrimaryContact { get; set; }

    public Student? Student { get; set; }
    public Parent? Parent { get; set; }
}
