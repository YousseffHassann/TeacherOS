using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Paymob callback for PLATFORM subscription payments — the platform's own merchant account,
/// verified with the HMAC secret from configuration (no tenant credentials involved). Same trust
/// model as <see cref="PaymobWebhookService"/>: the unsigned merchant reference only LOCATES the
/// pending payment; the signature authenticates; the SIGNED order id binds; the transaction id
/// dedupes; and only the stored amount is credited.
/// </summary>
public sealed class PlatformBillingWebhookService(
    AppDbContext db,
    IPaymentGateway gateway,
    ISubscriptionStatusCache statusCache,
    IOptions<PlatformBillingOptions> options,
    IClock clock,
    ILogger<PlatformBillingWebhookService> logger) : IPlatformBillingWebhookService
{
    public async Task<WebhookProcessResult> ProcessCallbackAsync(
        string rawBody, string? receivedHmac, CancellationToken ct = default)
    {
        var reference = gateway.ReadCallbackReference(rawBody);
        if (string.IsNullOrEmpty(reference))
            return WebhookProcessResult.IntentNotFound;

        // The callback carries no principal, so the tenant query filter would hide the row.
        var payment = await db.Set<PlatformPayment>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.SpecialReference == reference, ct);
        if (payment is null)
        {
            logger.LogWarning("Platform billing callback for unknown reference {Reference}", reference);
            return WebhookProcessResult.IntentNotFound;
        }

        var creds = PlatformBillingService.BuildPlatformCredentials(options.Value);
        if (creds is null)
        {
            logger.LogError("Platform billing callback received but PlatformBilling Paymob credentials are not configured");
            return WebhookProcessResult.SignatureInvalid;
        }

        var result = gateway.VerifyAndParseCallback(rawBody, receivedHmac, creds);
        if (result is null)
        {
            logger.LogWarning("Platform billing callback signature rejected for reference {Reference}", reference);
            return WebhookProcessResult.SignatureInvalid;
        }

        // Dedupe on the signed transaction id — a retried delivery must not add months twice.
        var alreadySeen = await db.Set<PlatformPayment>()
            .IgnoreQueryFilters()
            .AnyAsync(p => p.GatewayTransactionId == result.GatewayTransactionId, ct);
        if (alreadySeen || payment.Status == PlatformPaymentStatus.Paid)
            return WebhookProcessResult.Duplicate;

        // Bind the SIGNED order id to the stored row (defeats cross-payment retargeting).
        if (!string.IsNullOrEmpty(payment.GatewayOrderId)
            && !string.Equals(payment.GatewayOrderId, result.GatewayOrderId, StringComparison.Ordinal))
            return await RecordFailureAsync(payment, result.GatewayTransactionId,
                "order.id does not match the stored payment", ct);

        // Credit only the server-stored amount.
        if (result.AmountCents != payment.AmountCents
            || !string.Equals(result.CurrencyCode, payment.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            return await RecordFailureAsync(payment, result.GatewayTransactionId,
                "amount/currency does not match the stored payment", ct);

        if (result.Pending) return WebhookProcessResult.Pending;
        if (!result.Success)
            return await RecordFailureAsync(payment, result.GatewayTransactionId, "gateway reported failure", ct);
        if (result.IsAuth && !result.IsCapture && !result.IsStandalonePayment)
            return WebhookProcessResult.Pending;

        // Credit: mark paid and extend the tenant's subscription by the stored months.
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == payment.TenantId, ct);
        if (tenant is null)
        {
            logger.LogError("Platform billing payment {PaymentId} references missing tenant {TenantId}",
                payment.Id, payment.TenantId);
            return WebhookProcessResult.IntentNotFound;
        }

        var paidUntil = PlatformBillingService.Extend(tenant.SubscribedUntilUtc, clock.UtcNow, payment.Months);
        tenant.SubscribedUntilUtc = paidUntil;
        payment.Status = PlatformPaymentStatus.Paid;
        payment.GatewayTransactionId = result.GatewayTransactionId;
        payment.PaidAtUtc = clock.UtcNow;
        payment.PaidUntilUtc = paidUntil;

        await db.SaveChangesAsync(ct);
        statusCache.Invalidate(tenant.Id);
        logger.LogInformation("Platform subscription payment credited for tenant {TenantId}: paid until {PaidUntil}",
            tenant.Id, paidUntil);
        return WebhookProcessResult.Credited;
    }

    private async Task<WebhookProcessResult> RecordFailureAsync(
        PlatformPayment payment, string gatewayTransactionId, string reason, CancellationToken ct)
    {
        payment.Status = PlatformPaymentStatus.Failed;
        payment.GatewayTransactionId = gatewayTransactionId;
        payment.FailureReason = reason;
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Platform billing payment {PaymentId} not credited: {Reason}", payment.Id, reason);
        return reason == "gateway reported failure" ? WebhookProcessResult.Failed : WebhookProcessResult.Mismatch;
    }
}
