using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Attendance;

/// <summary>
/// One attendance sheet. A group sheet (<see cref="GroupId"/> set) lists that group's members —
/// plus, when it is for a lesson, the students who enrolled in the lesson on their own. A lesson
/// sheet (no group, <see cref="LessonId"/> set) belongs to the lesson itself, the way a lesson
/// taught in several sittings or sold as a course of its own takes attendance: everyone who can
/// attend the lesson is on it, whatever their group.
/// </summary>
public class AttendanceSession : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    /// <summary>Null for a lesson sheet.</summary>
    public Guid? GroupId { get; set; }
    public Guid? LessonId { get; set; }
    public DateTime SessionDateUtc { get; set; }
    public string? Notes { get; set; }
    /// <summary>When the sheet was closed — by the teacher ending the lesson, or on its own a few
    /// hours after the session. Closing marks everyone still unmarked absent, once; null while the
    /// lesson is still running, so a student who is merely late is not absent yet. Marks can still
    /// be corrected afterwards.</summary>
    public DateTime? EndedAtUtc { get; set; }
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
    /// <summary>The group the student attended through: the sheet's group, or on a lesson sheet the
    /// student's own group among the lesson's. Null for a student who is in none of them (they came
    /// in on their own enrollment). Group reports and per-session billing count by it.</summary>
    public Guid? GroupId { get; set; }
    /// <summary>The student attended under their own enrollment in the lesson: they paid for it
    /// already, so the sitting never accrues a per-session charge.</summary>
    public bool ViaLessonEnrollment { get; set; }

    public AttendanceSession? Session { get; set; }
    public Student? Student { get; set; }
}
