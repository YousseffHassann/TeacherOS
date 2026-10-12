using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Attendance;

public class AttendanceSession : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid GroupId { get; set; }
    public Guid? LessonId { get; set; }
    public DateTime SessionDateUtc { get; set; }
    public string? Notes { get; set; }
    public bool IsDeleted { get; set; }

    public Group? Group { get; set; }
    public ICollection<AttendanceRecord> Records { get; set; } = new List<AttendanceRecord>();
}

public enum AttendanceStatus
{
    Present = 1,
    Absent = 2,
    Late = 3,
    Excused = 4
}

public enum CheckinMethod
{
    Manual = 1,
    Qr = 2,
    ExternalCode = 3,
    /// <summary>Followed the lesson's live broadcast for long enough to count as present.</summary>
    Online = 4
}

public class AttendanceRecord : BaseEntity
{
    public Guid AttendanceSessionId { get; set; }
    public Guid StudentId { get; set; }
    public AttendanceStatus Status { get; set; }
    public string? Note { get; set; }
    public CheckinMethod Method { get; set; } = CheckinMethod.Manual;
    public DateTime RecordedAtUtc { get; set; }

    public AttendanceSession? Session { get; set; }
    public Student? Student { get; set; }
}
