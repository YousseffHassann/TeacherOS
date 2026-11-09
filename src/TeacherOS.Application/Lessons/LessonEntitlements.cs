using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

/// <summary>What a student can reach: their active groups, those groups' courses, and the
/// lessons they enrolled in on their own (active enrollments only, with when each one ends;
/// null = for good).</summary>
public sealed record LessonScope(
    IReadOnlySet<Guid> GroupIds,
    IReadOnlySet<Guid> CourseIds,
    IReadOnlyDictionary<Guid, DateTime?> Owned)
{
    public IReadOnlySet<Guid> OwnedLessonIds { get; } = Owned.Keys.ToHashSet();
}

public interface ILessonEntitlements
{
    Task<LessonScope> ScopeOfAsync(Guid studentId, CancellationToken ct = default);
    /// <summary>The student's active enrollments, by lesson: when each one ends (null = for good).</summary>
    Task<IReadOnlyDictionary<Guid, DateTime?>> OwnedLessonsAsync(Guid studentId, CancellationToken ct = default);
    Task<bool> OwnsAsync(Guid studentId, Guid lessonId, CancellationToken ct = default);
    /// <summary>Students with an active enrollment in the lesson.</summary>
    Task<IReadOnlyList<Guid>> OwnersOfAsync(Guid lessonId, CancellationToken ct = default);
    /// <summary>True when the lesson can only be opened by enrolling in it.</summary>
    Task<bool> IsPurchaseOnlyAsync(Guid lessonId, CancellationToken ct = default);
    /// <summary>Owner, or a member of a group the lesson is delivered to (unless it is purchase-only).
    /// Fee and progression locks are not considered. <paramref name="lesson"/> must have its Sessions loaded.</summary>
    Task<bool> CanAccessAsync(Lesson lesson, Guid studentId, CancellationToken ct = default);
    /// <summary>Every student who can open the lesson: its groups (unless purchase-only) and its owners.
    /// <paramref name="lesson"/> must have its Sessions loaded.</summary>
    Task<IReadOnlyList<Guid>> AudienceAsync(Lesson lesson, CancellationToken ct = default);
    /// <summary>
    /// Throws unless the student may open the lesson's content now. An owner always may: they paid
    /// for this lesson, so neither the tuition window nor the course's progression gates apply.
    /// Through a group, the tuition window, the progression gates and group membership all apply.
    /// <paramref name="lesson"/> must have its Sessions loaded.
    /// </summary>
    Task EnsureStudentCanOpenAsync(Lesson lesson, Guid studentId, CancellationToken ct = default);
}

/// <summary>
/// The one place that decides whether a student may open a lesson, now that a lesson can be a
/// course of its own. Every content path (lesson page, files, videos, comments, live) asks here.
/// </summary>
public sealed class LessonEntitlements(
    IRepository<GroupStudent> groupEnrollments,
    IRepository<LessonEnrollment> lessonEnrollments,
    IRepository<Lesson> lessons,
    IPaymentService payments,
    ILessonGateService lessonGates,
    IClock clock) : ILessonEntitlements
{
    public async Task<LessonScope> ScopeOfAsync(Guid studentId, CancellationToken ct = default)
    {
        var groups = await groupEnrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        var owned = await OwnedLessonsAsync(studentId, ct);
        return new LessonScope(
            groups.Select(g => g.GroupId).ToHashSet(),
            groups.Select(g => g.CourseId).ToHashSet(),
            owned);
    }

    public async Task<IReadOnlyDictionary<Guid, DateTime?>> OwnedLessonsAsync(Guid studentId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        return await lessonEnrollments.Query()
            .Where(e => e.StudentId == studentId && e.RevokedAtUtc == null &&
                (e.ExpiresAtUtc == null || e.ExpiresAtUtc > now))
            .ToDictionaryAsync(e => e.LessonId, e => e.ExpiresAtUtc, ct);
    }

    public Task<bool> OwnsAsync(Guid studentId, Guid lessonId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        return lessonEnrollments.Query().AnyAsync(e =>
            e.StudentId == studentId && e.LessonId == lessonId && e.RevokedAtUtc == null &&
            (e.ExpiresAtUtc == null || e.ExpiresAtUtc > now), ct);
    }

    public async Task<IReadOnlyList<Guid>> OwnersOfAsync(Guid lessonId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        return await lessonEnrollments.Query()
            .Where(e => e.LessonId == lessonId && e.RevokedAtUtc == null &&
                (e.ExpiresAtUtc == null || e.ExpiresAtUtc > now))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
    }

    public Task<bool> IsPurchaseOnlyAsync(Guid lessonId, CancellationToken ct = default) =>
        lessons.Query().AnyAsync(l => l.Id == lessonId && l.AccessMode == LessonAccessMode.PurchaseOnly, ct);

    public async Task<bool> CanAccessAsync(Lesson lesson, Guid studentId, CancellationToken ct = default) =>
        await OwnsAsync(studentId, lesson.Id, ct) ||
        (lesson.AccessMode != LessonAccessMode.PurchaseOnly &&
         await groupEnrollments.Query().AnyAsync(LessonAudience.EnrolledIn(lesson, studentId), ct));

    public async Task<IReadOnlyList<Guid>> AudienceAsync(Lesson lesson, CancellationToken ct = default)
    {
        var owners = await OwnersOfAsync(lesson.Id, ct);
        if (lesson.AccessMode == LessonAccessMode.PurchaseOnly) return owners;

        var members = await groupEnrollments.Query()
            .Where(LessonAudience.AudienceOf(lesson))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
        return members.Union(owners).ToList();
    }

    public async Task EnsureStudentCanOpenAsync(Lesson lesson, Guid studentId, CancellationToken ct = default)
    {
        if (await OwnsAsync(studentId, lesson.Id, ct)) return;

        if (lesson.AccessMode == LessonAccessMode.PurchaseOnly)
            throw new ForbiddenAccessException(PurchaseRequiredMessage());

        // Payment lapse locks group materials newer than the paid period.
        var paidThrough = await payments.GetPaidThroughUtcAsync(studentId, ct);
        if (paidThrough is { } limit && clock.UtcNow > limit
            && (lesson.LessonDateUtc ?? lesson.CreatedAtUtc) > limit)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This lesson is locked until the fees are settled.",
                "هذا الدرس مقفول حتى سداد المصاريف."));

        // Progression gate (quiz + video).
        await lessonGates.EnsureNotLockedAsync(studentId, lesson.Id, ct);

        if (!await groupEnrollments.Query().AnyAsync(LessonAudience.EnrolledIn(lesson, studentId), ct))
            throw new ForbiddenAccessException(lesson.AccessMode == LessonAccessMode.GroupsOrPurchase
                ? PurchaseRequiredMessage()
                : ValidationMessages.L("You are not enrolled in this lesson's group.", "أنت غير مسجّل في مجموعة هذا الدرس."));
    }

    public static string PurchaseRequiredMessage() => ValidationMessages.L(
        "This lesson is sold on its own — enroll in it to open it.",
        "هذه الحصة تُباع منفصلة — اشترك فيها لتفتحها.");
}
