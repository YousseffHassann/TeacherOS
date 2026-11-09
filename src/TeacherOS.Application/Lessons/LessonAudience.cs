using System.Linq.Expressions;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

/// <summary>
/// Who a lesson is delivered to. A lesson with sessions reaches exactly the sessions' groups;
/// without sessions it reaches its own group, or every group of its course when group-less.
/// On top of that, a lesson sold on its own (<see cref="LessonAccessMode"/>) is open to every
/// student who enrolled in it, and a purchase-only lesson to them alone.
/// The shapes are expression trees so the rule runs inside the database query — a
/// materialized <c>lesson.Sessions</c> inside a query cannot be translated.
/// </summary>
public static class LessonAudience
{
    /// <summary>
    /// Lessons a student can open: the ones they enrolled in, plus the ones their groups
    /// receive — except purchase-only lessons, which group members buy like everyone else.
    /// </summary>
    public static Expression<Func<Lesson, bool>> OpenTo(LessonScope scope)
    {
        // Plain collections, so Contains binds to Enumerable.Contains, which EF translates.
        IReadOnlyCollection<Guid> groupIds = scope.GroupIds;
        IReadOnlyCollection<Guid> courseIds = scope.CourseIds;
        IReadOnlyCollection<Guid> owned = scope.OwnedLessonIds;
        return l => owned.Contains(l.Id) ||
            (l.AccessMode != LessonAccessMode.PurchaseOnly &&
             (l.Sessions.Any(s => groupIds.Contains(s.GroupId)) ||
              (!l.Sessions.Any() &&
               (l.GroupId == null ? courseIds.Contains(l.CourseId) : groupIds.Contains(l.GroupId.Value)))));
    }

    /// <summary>
    /// What a student's lesson list shows: everything <see cref="OpenTo"/> them, plus the
    /// purchase-only lessons of their own courses, as cards they can buy.
    /// </summary>
    public static Expression<Func<Lesson, bool>> VisibleTo(LessonScope scope)
    {
        IReadOnlyCollection<Guid> groupIds = scope.GroupIds;
        IReadOnlyCollection<Guid> courseIds = scope.CourseIds;
        IReadOnlyCollection<Guid> owned = scope.OwnedLessonIds;
        return l => owned.Contains(l.Id) ||
            l.Sessions.Any(s => groupIds.Contains(s.GroupId)) ||
            (!l.Sessions.Any() &&
             (l.GroupId == null ? courseIds.Contains(l.CourseId) : groupIds.Contains(l.GroupId.Value)));
    }

    /// <summary>
    /// Lessons that reach a student enrolled in <paramref name="groupIds"/> (whose courses are
    /// <paramref name="courseIds"/>), whatever their access mode — what their courses contain,
    /// including purchase-only lessons they still have to buy. Use <see cref="OpenTo"/> to decide access.
    /// </summary>
    public static Expression<Func<Lesson, bool>> ReachesGroups(IReadOnlyCollection<Guid> groupIds, IReadOnlyCollection<Guid> courseIds) =>
        l => l.Sessions.Any(s => groupIds.Contains(s.GroupId)) ||
             (!l.Sessions.Any() &&
              (l.GroupId == null ? courseIds.Contains(l.CourseId) : groupIds.Contains(l.GroupId.Value)));

    /// <summary>Every active enrollment in the group audience of <paramref name="lesson"/> (its Sessions must be loaded).
    /// Group placement only: buyers come from <see cref="ILessonEntitlements.AudienceAsync"/>.</summary>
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

    /// <summary>Active enrollments that place <paramref name="studentId"/> in the group audience of <paramref name="lesson"/>
    /// (its Sessions must be loaded). Group placement only: whether they may open it is
    /// <see cref="ILessonEntitlements.CanAccessAsync"/>.</summary>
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
