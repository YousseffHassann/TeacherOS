using Hangfire;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Attendance;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Ends the attendance sheets a teacher forgot to end: four hours after the session, everyone
/// still unmarked is marked absent and their parents are alerted — exactly what the "End lesson"
/// button does. Without it a forgotten sheet would leave its no-shows unmarked forever, missing
/// from every attendance rate.
/// </summary>
public sealed class AttendanceAutoEndJob(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IClock clock,
    Microsoft.Extensions.Logging.ILogger<AttendanceAutoEndJob> logger)
{
    public static readonly TimeSpan EndAfter = TimeSpan.FromHours(4);

    [AutomaticRetry(Attempts = 0)] // recurring: the next run is the retry
    public async Task RunAsync(CancellationToken ct)
    {
        var cutoff = clock.UtcNow - EndAfter;

        // Cross-tenant sweep (recurring job, no principal): only ids leave this query — the
        // work itself runs below under each sheet's own tenant scope. A sheet opened today for
        // a past date (attendance entered after the fact) gets its four hours from when it was
        // opened, so it does not close under the teacher's hands.
        var due = await db.AttendanceSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.EndedAtUtc == null && !s.IsDeleted
                        && s.SessionDateUtc < cutoff && s.CreatedAtUtc < cutoff)
            .Select(s => new { s.Id, s.TenantId })
            .ToListAsync(ct);

        foreach (var sheet in due)
        {
            using var scope = scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>().Set(sheet.TenantId, null);
            var attendance = scope.ServiceProvider.GetRequiredService<IAttendanceService>();
            try
            {
                await attendance.EndSessionAsync(sheet.Id, null, ct);
                logger.LogInformation("Ended attendance sheet {SessionId}: left open for over {Hours}h", sheet.Id, EndAfter.TotalHours);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not auto-end attendance sheet {SessionId}; it is retried on the next run.", sheet.Id);
            }
        }
    }
}
