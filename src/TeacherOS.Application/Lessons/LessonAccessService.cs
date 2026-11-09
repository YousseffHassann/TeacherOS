using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Lessons;

public interface ILessonAccessService
{
    /// <summary>
    /// Throws unless the caller may open the lesson's content. Teachers/admins: tenant scope
    /// suffices (returns null). Students: the checked student profile is returned for
    /// follow-up rules. <paramref name="lesson"/> must have its Sessions loaded.
    /// </summary>
    Task<Student?> EnsureCanViewAsync(Lesson lesson, CancellationToken ct = default);
}

/// <summary>
/// The one rule for who may open a lesson's protected content — its files and its live
/// broadcast alike. Enforced wherever a playback grant is issued, so it holds even against
/// direct API calls.
/// </summary>
public sealed class LessonAccessService(
    IRepository<Student> students,
    ILessonEntitlements entitlements,
    ICurrentUser currentUser) : ILessonAccessService
{
    public async Task<Student?> EnsureCanViewAsync(Lesson lesson, CancellationToken ct = default)
    {
        if (currentUser.IsInRole(RoleNames.Teacher) ||
            currentUser.IsInRole(RoleNames.CenterAdmin) ||
            currentUser.IsInRole(RoleNames.PlatformAdmin))
            return null;

        if (!lesson.IsPublished)
            throw new ForbiddenAccessException(ValidationMessages.L("This lesson is not published.", "هذا الدرس غير منشور."));

        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.",
                "حسابك غير نشط — تواصل مع السنتر."));

        // Owners, or group members past the tuition window, progression gates and membership.
        await entitlements.EnsureStudentCanOpenAsync(lesson, student.Id, ct);
        return student;
    }
}
