using Hangfire;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Mastery;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Friday afternoon: every center that turned weekly parent reports on sends each student's
/// report (see <see cref="IParentReportService.RunScheduledAsync"/>). A run that is late or
/// repeated is harmless: a student's parents get at most one report a week.
/// </summary>
public sealed class WeeklyParentReportJob(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    ILogger<WeeklyParentReportJob> logger)
{
    [AutomaticRetry(Attempts = 0)] // recurring: next week is the retry, and a manual send covers the gap
    public async Task RunAsync(CancellationToken ct)
    {
        // Cross-tenant sweep (recurring job, no principal): only ids leave this query.
        var tenantIds = await db.Tenants.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.IsActive && t.WeeklyParentReportsEnabled)
            .Select(t => t.Id)
            .ToListAsync(ct);

        foreach (var tenantId in tenantIds)
        {
            using var scope = scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>().Set(tenantId, null);
            try
            {
                var sent = await scope.ServiceProvider.GetRequiredService<IParentReportService>().RunScheduledAsync(ct);
                logger.LogInformation("Sent {Count} weekly parent reports for tenant {TenantId}", sent, tenantId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Weekly parent reports failed for tenant {TenantId}; teachers can still send them from the mastery map.", tenantId);
            }
        }
    }
}
