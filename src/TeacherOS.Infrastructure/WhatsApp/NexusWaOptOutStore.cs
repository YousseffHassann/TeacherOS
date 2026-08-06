using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Notifications;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// EF-backed opt-out mirror. Runs from singleton senders and detached send loops, so it
/// opens its own DI scope per call (the Telegram polling service pattern) and resolves the
/// owning center from the NexusWa instance id — there is no ambient tenant where sends run.
/// Never throws into a send path: the check fails open (NexusWa still enforces opt-out
/// platform-side) and the write fails quiet-but-logged.
/// </summary>
public sealed class NexusWaOptOutStore(
    IServiceScopeFactory scopeFactory,
    ILogger<NexusWaOptOutStore> logger) : IWhatsAppOptOutStore
{
    public async Task<bool> IsOptedOutAsync(
        string nexusWaInstanceId, string phoneDigits, CancellationToken ct = default)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.WhatsAppOptOuts.IgnoreQueryFilters()
                .AnyAsync(o => o.PhoneDigits == phoneDigits && db.Tenants.Any(t =>
                    t.Id == o.TenantId && t.NexusWaInstanceId == nexusWaInstanceId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex,
                "WhatsApp opt-out check failed; sending anyway (NexusWa still enforces its own)");
            return false;
        }
    }

    public async Task RecordAsync(
        string nexusWaInstanceId, string phoneDigits, string source, CancellationToken ct = default)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tenantId = await db.Tenants
                .Where(t => t.NexusWaInstanceId == nexusWaInstanceId)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(ct);
            if (tenantId is null)
            {
                logger.LogWarning(
                    "WhatsApp opt-out signal for unknown NexusWa instance {Instance}; dropped",
                    nexusWaInstanceId);
                return;
            }

            // Scope the write like a background job: audit columns and tenant stamping
            // behave as if the center itself were acting.
            scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>()
                .Set(tenantId.Value, userId: null, roles: []);
            db.WhatsAppOptOuts.Add(new WhatsAppOptOut
            {
                TenantId = tenantId.Value,
                PhoneDigits = phoneDigits,
                Source = source,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The (TenantId, PhoneDigits) unique index won a race: already recorded — the
            // outcome this method promises, so nothing to do.
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Recording WhatsApp opt-out failed for instance {Instance}",
                nexusWaInstanceId);
        }
    }
}
