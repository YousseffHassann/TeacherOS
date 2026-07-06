using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Dashboard;

public sealed record TeacherDashboardDto(
    int TotalStudents,
    int ActiveStudents,
    int OverduePaymentsCount,
    int MissingHomeworkCount,
    LicenseStatus License);

public interface ITeacherDashboardService
{
    Task<TeacherDashboardDto> GetAsync(CancellationToken ct = default);
}

public sealed class TeacherDashboardService(
    IRepository<Student> students,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<GroupStudent> enrollments,
    IPaymentService paymentService,
    ILicenseService licenseService) : ITeacherDashboardService
{
    public async Task<TeacherDashboardDto> GetAsync(CancellationToken ct = default)
    {
        var total = await students.Query().CountAsync(ct);
        var active = await students.Query().CountAsync(s => s.IsActive, ct);
        var overdue = (await paymentService.GetOverdueAsync(ct)).Count;
        var missingHomework = await CountMissingHomeworkAsync(ct);

        return new TeacherDashboardDto(total, active, overdue, missingHomework, licenseService.GetStatus());
    }

    /// <summary>Missing submissions across all published assignments (targeted students only).</summary>
    private async Task<int> CountMissingHomeworkAsync(CancellationToken ct)
    {
        var published = await assignments.Query()
            .Where(a => a.Status == AssessmentStatus.Published)
            .Select(a => new { a.Id, a.GroupId, a.CourseId })
            .ToListAsync(ct);
        if (published.Count == 0) return 0;

        var missing = 0;
        foreach (var assignment in published)
        {
            var targeted = await enrollments.Query()
                .Where(e => e.Status == GroupStudentStatus.Active &&
                    (assignment.GroupId == null
                        ? e.Group!.CourseId == assignment.CourseId
                        : e.GroupId == assignment.GroupId))
                .Select(e => e.StudentId)
                .Distinct()
                .CountAsync(ct);
            var submitted = await submissions.Query()
                .CountAsync(s => s.AssignmentId == assignment.Id, ct);
            missing += Math.Max(0, targeted - submitted);
        }
        return missing;
    }
}
