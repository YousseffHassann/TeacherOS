using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Academics;

public class Group : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public required string Name { get; set; }
    /// <summary>Maximum active enrollments; null means unlimited.</summary>
    public int? Capacity { get; set; }
    /// <summary>Free-text schedule for the MVP, e.g. "Mon/Wed 6 PM".</summary>
    public string? ScheduleSummary { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public ICollection<GroupStudent> Enrollments { get; set; } = new List<GroupStudent>();
}

public enum GroupStudentStatus
{
    Active = 1,
    Dropped = 2,
    Completed = 3
}

public class GroupStudent : BaseEntity
{
    public Guid GroupId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime EnrolledAtUtc { get; set; }
    public GroupStudentStatus Status { get; set; } = GroupStudentStatus.Active;

    public Group? Group { get; set; }
    public Student? Student { get; set; }
}
