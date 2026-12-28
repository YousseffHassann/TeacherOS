using Hangfire;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Asks Kashier about payments whose webhook has not arrived. A family that paid cash at a kiosk has
/// no other way to be credited if that one delivery is lost.
/// </summary>
public sealed class KashierReconciliationJob(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IClock clock,
    ILogger<KashierReconciliationJob> logger)
{
    /// <summary>Lookups are sequential and Kashier rate-limits bursts, so each run takes a bounded
    /// batch — least recently asked first, which keeps a long queue moving evenly.</summary>
    private const int BatchSize = 60;

    /// <summary>Leaves the normal webhook time to arrive first.</summary>
    private static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(5);

    [DisableConcurrentExecution(timeoutInSeconds: 30)]
    [AutomaticRetry(Attempts = 0)] // the next scheduled run is the retry
    public async Task RunAsync(CancellationToken ct)
    {
        var createdBefore = clock.UtcNow - MinimumAge;
        var due = await db.PaymentIntents.IgnoreQueryFilters()
            .Where(i => i.Provider == PaymentProvider.Kashier && i.Status == PaymentIntentStatus.Pending
                && i.CreatedAtUtc < createdBefore)
            .OrderBy(i => i.LastInquiryAtUtc) // never asked (null) sorts first
            .Select(i => i.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var failed = 0;
        foreach (var intentId in due)
        {
            // A scope each: settling re-scopes the request to that intent's tenant.
            using var scope = scopeFactory.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<IKashierWebhookService>().ReconcileAsync(intentId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++; // one center's bad key must not stop everyone else's payments
                logger.LogWarning(ex, "Kashier reconciliation failed for intent {IntentId}", intentId);
            }
        }

        if (due.Count > 0)
            logger.LogInformation("Kashier reconciliation: asked about {Count} payments, {Failed} lookups failed", due.Count, failed);
    }
}
