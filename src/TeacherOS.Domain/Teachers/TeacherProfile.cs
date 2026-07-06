using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Teachers;

public class TeacherProfile : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string? Bio { get; set; }
    public string? Specialization { get; set; }
    public bool IsActive { get; set; } = true;
}
