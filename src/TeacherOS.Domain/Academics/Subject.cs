using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Academics;

public class Subject : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsDeleted { get; set; }
}
