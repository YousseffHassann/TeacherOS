using System.Linq.Expressions;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

/// <summary>
/// Who a lesson is delivered to. A lesson with sessions reaches exactly the sessions' groups;
/// without sessions it reaches its own group, or every group of its course when group-less.
/// Both shapes are expression trees so the rule runs inside the database query — a
/// materialized <c>lesson.Sessions</c> inside a query cannot be translated.
/// </summary>
public static class LessonAudience
{
    /// <summary>Lessons visible to a student enrolled in <paramref name="groupIds"/> (whose courses are <paramref name="courseIds"/>).</summary>
    public static Expression<Func<Lesson, bool>> DeliveredTo(IReadOnlyCollection<Guid> groupIds, IReadOnlyCollection<Guid> courseIds) =>
        l => l.Sessions.Any(s => groupIds.Contains(s.GroupId)) ||
             (!l.Sessions.Any() &&
              (l.GroupId == null ? courseIds.Contains(l.CourseId) : groupIds.Contains(l.GroupId.Value)));

    /// <summary>Every active enrollment in the audience of <paramref name="lesson"/> (its Sessions must be loaded).</summary>
    public static Expression<Func<GroupStudent, bool>> AudienceOf(Lesson lesson)
    {
        var sessionGroupIds = lesson.Sessions.Select(s => s.GroupId).ToList();
        if (sessionGroupIds.Count > 0)
            return e => e.Status == GroupStudentStatus.Active && sessionGroupIds.Contains(e.GroupId);
        if (lesson.GroupId is { } groupId)
            return e => e.Status == GroupStudentStatus.Active && e.GroupId == groupId;
        var courseId = lesson.CourseId;
        return e => e.Status == GroupStudentStatus.Active && e.Group!.CourseId == courseId;
    }

    /// <summary>Active enrollments that place <paramref name="studentId"/> in the audience of <paramref name="lesson"/> (its Sessions must be loaded).</summary>
    public static Expression<Func<GroupStudent, bool>> EnrolledIn(Lesson lesson, Guid studentId)
    {
        var sessionGroupIds = lesson.Sessions.Select(s => s.GroupId).ToList();
        if (sessionGroupIds.Count > 0)
            return e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active && sessionGroupIds.Contains(e.GroupId);
        if (lesson.GroupId is { } groupId)
            return e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active && e.GroupId == groupId;
        var courseId = lesson.CourseId;
        return e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active && e.Group!.CourseId == courseId;
    }
}
