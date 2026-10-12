using Hangfire;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Lessons;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Finishes what a live lesson's host did not wait for or forgot:
/// - a protected session whose recording was not ready when it ended is asked for again,
///   until the recording is in the lesson's materials;
/// - a session left running long after any class would be over is ended, so the lesson does
///   not stay "live" forever and its students still get their attendance.
/// Opening the lesson page does the first of these too, so a host that keeps no background
/// worker alive (idle shared hosting) loses nothing but promptness.
/// </summary>
public sealed class LiveSessionMaintenanceJob(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IClock clock,
    Microsoft.Extensions.Logging.ILogger<LiveSessionMaintenanceJob> logger)
{
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromHours(8);

    [AutomaticRetry(Attempts = 0)] // recurring: the next run is the retry
    public async Task RunAsync(CancellationToken ct)
    {
        var abandonedBefore = clock.UtcNow - AbandonedAfter;

        // Cross-tenant sweep (recurring job, no principal): only ids leave this query — the
        // work itself runs below under each session's own tenant scope.
        var due = await db.LiveSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(s => (s.Status == LiveSessionStatus.Live && s.StartedAtUtc < abandonedBefore)
                        || (s.Status == LiveSessionStatus.Ended && s.RecordingStatus == LiveRecordingStatus.Pending))
            .Select(s => new { s.Id, s.TenantId, s.Status })
            .ToListAsync(ct);

        foreach (var session in due)
        {
            using var scope = scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>().Set(session.TenantId, null);
            var liveSessions = scope.ServiceProvider.GetRequiredService<ILiveSessionService>();
            try
            {
                if (session.Status == LiveSessionStatus.Live)
                {
                    await liveSessions.EndAsync(session.Id, ct);
                    logger.LogInformation("Ended live session {SessionId}: left running for over {Hours}h", session.Id, AbandonedAfter.TotalHours);
                }
                else
                {
                    await liveSessions.SyncRecordingAsync(session.Id, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Live session maintenance failed for {SessionId}; it is retried on the next run.", session.Id);
            }
        }
    }
}
