using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// The trust boundary for Paymob's server-to-server "Transaction Processed" callback. HMAC is the
/// SOLE authenticator (no JWT). The tenant is resolved from the STORED intent (never the callback);
/// the credit itself is written by <see cref="GatewayPaymentSettlement"/>.
/// Mirrors the design in docs/payments-online-integration.md (§5, §9).
/// </summary>
public sealed class PaymobWebhookService(
    AppDbContext db,
    IPaymentGateway gateway,
    IPaymentGatewayCredentialProvider credentials,
    GatewayPaymentSettlement settlement,
    ILogger<PaymobWebhookService> logger) : IPaymobWebhookService
{
    public async Task<WebhookProcessResult> ProcessProcessedCallbackAsync(
        string rawBody, string? receivedHmac, CancellationToken ct = default)
    {
        // 1. PRE-TRUST: locate the intent (hence tenant) from the merchant reference. This value is
        //    NOT signed, so it is used only to pick which intent/tenant secret to verify against.
        var reference = gateway.ReadCallbackReference(rawBody);
        if (string.IsNullOrEmpty(reference))
            return WebhookProcessResult.IntentNotFound;

        var intent = await db.PaymentIntents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Provider == PaymentProvider.Paymob && i.SpecialReference == reference, ct);
        if (intent is null)
        {
            logger.LogWarning("Paymob callback for unknown reference {Reference}", reference);
            return WebhookProcessResult.IntentNotFound;
        }

        // 2. Load THAT tenant's HMAC secret (bypassing the tenant filter, but keyed by the intent's
        //    tenant — never by anything the caller supplied) and verify. Fail closed: no creds or a
        //    bad signature credits nothing and persists nothing keyed by the (untrusted) txn id.
        var creds = await credentials.GetForTenantAsync(intent.TenantId, PaymentProvider.Paymob, intent.Environment, ct);
        if (creds is null)
        {
            logger.LogError("Paymob callback for tenant {TenantId} but no credentials are configured", intent.TenantId);
            return WebhookProcessResult.SignatureInvalid;
        }

        var result = gateway.VerifyAndParseCallback(rawBody, receivedHmac, creds);
        if (result is null)
        {
            logger.LogWarning("Paymob callback signature rejected for reference {Reference}", reference);
            return WebhookProcessResult.SignatureInvalid;
        }

        // 3. Everything after authentication — reconcile, dedupe, credit — is provider-neutral.
        return await settlement.SettleAsync(intent, result, creds.IntegrationIds, ct);
    }
}
