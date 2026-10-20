using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Students;

/// <summary>
/// The running number behind auto-assigned <see cref="Student.ExternalCode"/>s, one row per
/// center (<see cref="BaseEntity.Id"/> = the tenant id, so two first-ever allocations collide
/// on the primary key instead of creating two counters). <see cref="LastValue"/> is an EF
/// concurrency token: two approvals that read the same value cannot both commit the same code.
/// </summary>
public class StudentCodeSequence : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public int LastValue { get; set; }
}
