using Hangfire;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Housekeeping for Paymob payment intents. Paymob retries the processed callback on any non-200,
/// and our webhook is idempotent AND still credits an Expired intent, so a late delivery is always
/// recovered. This job ages abandoned intents out of "Pending" after a full settlement window and
/// surfaces the pending backlog for observability.
///
/// NOTE: active gateway inquiry (proactively pulling status for a callback Paymob NEVER delivers)
/// requires the merchant API key, whose storage is deferred with refunds (design D1); it is added
/// with that workstream. Until then, an Expired intent remains creditable by any later callback.
/// </summary>
public sealed class PaymobReconciliationJob(
    AppDbContext db,
    IClock clock,
    Microsoft.Extensions.Logging.ILogger<PaymobReconciliationJob> logger)
{
    private static readonly TimeSpan SettlementWindow = TimeSpan.FromHours(72);

    [AutomaticRetry(Attempts = 2)]
    public async Task RunAsync(CancellationToken ct)
    {
        var cutoff = clock.UtcNow - SettlementWindow;

        // Cross-tenant housekeeping: query bypasses the tenant filter (recurring job, no principal);
        // it only flips status on rows that are long past any chance of a first-time settlement.
        var stale = await db.PaymentIntents.IgnoreQueryFilters()
            .Where(i => i.Provider == PaymentProvider.Paymob
                && i.Status == PaymentIntentStatus.Pending && i.CreatedAtUtc < cutoff)
            .ToListAsync(ct);

        foreach (var intent in stale)
        {
            intent.Status = PaymentIntentStatus.Expired;
            intent.FailureReason = "No settlement within the reconciliation window.";
        }
        if (stale.Count > 0)
            await db.SaveChangesAsync(ct);

        var pending = await db.PaymentIntents.IgnoreQueryFilters()
            .CountAsync(i => i.Provider == PaymentProvider.Paymob && i.Status == PaymentIntentStatus.Pending, ct);

        logger.LogInformation(
            "Paymob reconciliation: expired {Expired} abandoned intents; {Pending} still pending",
            stale.Count, pending);
    }
}
