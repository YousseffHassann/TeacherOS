using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Academics;

public class Course : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid SubjectId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public string? GradeLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }

    public Subject? Subject { get; set; }
    public ICollection<Group> Groups { get; set; } = new List<Group>();
}
