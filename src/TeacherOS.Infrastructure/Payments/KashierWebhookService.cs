using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// The trust boundary for Kashier: its webhooks, and our own lookups for the ones that never arrive.
/// Same model as <see cref="PaymobWebhookService"/> — the tenant comes from the STORED intent, the
/// signature is the sole authenticator, and <see cref="GatewayPaymentSettlement"/> writes the credit.
/// </summary>
public sealed class KashierWebhookService(
    AppDbContext db,
    IKashierGateway gateway,
    IPaymentGatewayCredentialProvider credentials,
    GatewayPaymentSettlement settlement,
    IClock clock,
    ILogger<KashierWebhookService> logger) : IKashierWebhookService
{
    /// <summary>How long after the checkout (or the kiosk code) lapses a payment may still turn up.</summary>
    private static readonly TimeSpan SettlementWindow = TimeSpan.FromHours(72);

    public async Task<WebhookProcessResult> ProcessCallbackAsync(
        string rawBody, string? receivedSignature, CancellationToken ct = default)
    {
        // PRE-TRUST: only picks whose key to verify with.
        var reference = gateway.ReadCallbackReference(rawBody);
        if (string.IsNullOrEmpty(reference))
            return WebhookProcessResult.IntentNotFound;

        var intent = await db.PaymentIntents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Provider == PaymentProvider.Kashier && i.SpecialReference == reference, ct);
        if (intent is null)
        {
            logger.LogWarning("Kashier webhook for an unknown reference");
            return WebhookProcessResult.IntentNotFound;
        }

        var creds = await credentials.GetForTenantAsync(intent.TenantId, PaymentProvider.Kashier, intent.Environment, ct);
        if (creds is null)
        {
            logger.LogError("Kashier webhook for tenant {TenantId} but no credentials are configured", intent.TenantId);
            return WebhookProcessResult.SignatureInvalid;
        }

        var result = gateway.VerifyAndParseCallback(rawBody, receivedSignature, creds);
        if (result is null)
        {
            logger.LogWarning("Kashier webhook signature rejected for intent {IntentId}", intent.Id);
            return WebhookProcessResult.SignatureInvalid;
        }

        return await settlement.SettleAsync(intent, result, creds.IntegrationIds, ct);
    }

    public async Task ReconcileAsync(Guid intentId, CancellationToken ct = default)
    {
        var intent = await db.PaymentIntents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Id == intentId && i.Provider == PaymentProvider.Kashier
                && i.Status == PaymentIntentStatus.Pending, ct);
        if (intent is null) return;

        // Stamped up front, so an intent whose lookup keeps failing still goes to the back of the queue.
        intent.LastInquiryAtUtc = clock.UtcNow;
        await db.SaveChangesAsync(ct);

        var creds = await credentials.GetForTenantAsync(intent.TenantId, PaymentProvider.Kashier, intent.Environment, ct);
        if (creds is not null
            && await gateway.FindCompletedPaymentAsync(intent.SpecialReference, creds, ct) is { } payment)
        {
            var outcome = await settlement.SettleAsync(intent, payment, creds.IntegrationIds, ct);
            logger.LogInformation("Kashier reconciliation settled intent {IntentId}: {Outcome}", intentId, outcome);
            return;
        }

        // Kashier has just confirmed there is no payment (or the account is gone and never will).
        var payableUntil = intent.KioskCodeExpiresAtUtc ?? intent.ClientSecretExpiresAtUtc ?? intent.CreatedAtUtc;
        if (payableUntil + SettlementWindow >= clock.UtcNow) return;
        intent.Status = PaymentIntentStatus.Expired; // a late webhook still credits an expired intent
        intent.FailureReason = "No settlement within the reconciliation window.";
        await db.SaveChangesAsync(ct);
    }
}
