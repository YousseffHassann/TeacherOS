using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Dashboard;

public sealed record TeacherDashboardDto(
    int TotalStudents,
    int ActiveStudents,
    int OverduePaymentsCount,
    int MissingHomeworkCount,
    SubscriptionStateDto? Subscription); // null for callers with no tenant (platform admin)

public interface ITeacherDashboardService
{
    Task<TeacherDashboardDto> GetAsync(CancellationToken ct = default);
}

public sealed class TeacherDashboardService(
    IRepository<Student> students,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<GroupStudent> enrollments,
    IRepository<Tenant> tenants,
    IPaymentService paymentService,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<PlatformBillingOptions> billingOptions) : ITeacherDashboardService
{
    public async Task<TeacherDashboardDto> GetAsync(CancellationToken ct = default)
    {
        var total = await students.Query().CountAsync(ct);
        var active = await students.Query().CountAsync(s => s.IsActive, ct);
        var overdue = (await paymentService.GetOverdueAsync(ct)).Count;
        var missingHomework = await CountMissingHomeworkAsync(ct);

        SubscriptionStateDto? subscription = null;
        if (currentUser.TenantId is { } tenantId)
        {
            var subscribedUntil = await tenants.Query()
                .Where(t => t.Id == tenantId)
                .Select(t => t.SubscribedUntilUtc)
                .FirstOrDefaultAsync(ct);
            subscription = PlatformBillingService.ComputeState(
                subscribedUntil, clock.UtcNow, billingOptions.Value.GraceDays);
        }

        return new TeacherDashboardDto(total, active, overdue, missingHomework, subscription);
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
