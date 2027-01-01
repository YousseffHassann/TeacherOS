using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Arena;

public sealed class XpChallenge : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public required string Title { get; set; }
    public required string Reward { get; set; }
    public int Target { get; set; }
    public DateTime StartsAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
}
