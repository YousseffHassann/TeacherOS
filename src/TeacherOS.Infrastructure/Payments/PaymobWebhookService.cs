using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// The trust boundary for Paymob's server-to-server "Transaction Processed" callback. HMAC is the
/// SOLE authenticator (no JWT). The tenant is resolved from the STORED intent (never the callback),
/// the credit is reconciled ONLY against the server-stored intended amount, and it is written
/// exactly once. Mirrors the design in docs/payments-online-integration.md (§5, §9).
/// </summary>
public sealed class PaymobWebhookService(
    AppDbContext db,
    IPaymentGateway gateway,
    IPaymentGatewayCredentialProvider credentials,
    IExecutionContextOverride executionContext,
    Application.Notifications.INotificationService notifications,
    IClock clock,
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
            .FirstOrDefaultAsync(i => i.SpecialReference == reference, ct);
        if (intent is null)
        {
            logger.LogWarning("Paymob callback for unknown reference {Reference}", reference);
            return WebhookProcessResult.IntentNotFound;
        }

        // 2. Load THAT tenant's HMAC secret (bypassing the tenant filter, but keyed by the intent's
        //    tenant — never by anything the caller supplied) and verify. Fail closed: no creds or a
        //    bad signature credits nothing and persists nothing keyed by the (untrusted) txn id.
        var creds = await credentials.GetForTenantAsync(intent.TenantId, intent.Environment, ct);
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

        // 3. Re-scope every write to the resolved tenant (empty roles → BypassTenantScope stays
        //    false → strict tenant isolation), exactly like a Hangfire job.
        executionContext.Set(intent.TenantId, userId: null, roles: []);

        // 4. Idempotency: a callback we have already recorded (same signed txn id) is a no-op.
        var alreadySeen = await db.PaymentGatewayEvents
            .IgnoreQueryFilters()
            .AnyAsync(e => e.Provider == PaymentProvider.Paymob && e.GatewayTransactionId == result.GatewayTransactionId, ct);
        if (alreadySeen)
            return WebhookProcessResult.Duplicate;

        // 5. Bind the SIGNED order.id to the stored intent (defeats cross-intent retargeting via the
        //    unsigned merchant_order_id). Enforced whenever the intent captured its order id.
        if (!string.IsNullOrEmpty(intent.GatewayOrderId)
            && !string.Equals(intent.GatewayOrderId, result.GatewayOrderId, StringComparison.Ordinal))
            return await RecordMismatchAsync(intent, result, "order.id does not match the intent", ct);

        // 6. Reversals (is_refunded / is_voided) arrive as follow-up callbacks on a prior credit.
        if (result.Kind is GatewayCallbackKind.Refund or GatewayCallbackKind.Void)
            return await RecordReversalAsync(intent, result, ct);

        // 7. Anti-tamper: credit ONLY the server-stored intended amount; reconcile the callback.
        if (result.AmountCents != intent.IntendedAmountCents
            || !string.Equals(result.CurrencyCode, intent.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            return await RecordMismatchAsync(intent, result, "amount/currency does not match the intent", ct);

        // 8. The transaction must belong to one of THIS tenant's configured integrations.
        if (creds.IntegrationIds.Count > 0 && !creds.IntegrationIds.Contains(result.IntegrationId))
            return await RecordMismatchAsync(intent, result, "integration id is not configured for this tenant", ct);

        // 9. Not a terminal success yet: async wallet/InstaPay stays pending; reconciliation settles it.
        if (result.Pending)
        {
            await RecordEventAsync(intent, result, PaymentEventOutcome.Pending, ct);
            return WebhookProcessResult.Pending;
        }
        if (!result.Success)
        {
            await RecordEventAsync(intent, result, PaymentEventOutcome.Failed, ct);
            return WebhookProcessResult.Failed;
        }

        // 10. Money must actually be CAPTURED — an authorization-only event is not a payment.
        if (result.IsAuth && !result.IsCapture && !result.IsStandalonePayment)
        {
            await RecordEventAsync(intent, result, PaymentEventOutcome.Pending, ct);
            return WebhookProcessResult.Pending;
        }

        // 11. Idempotent credit. Already terminal (Paid/Refunded) → no-op. An Expired intent is
        //     still credited: async wallet/InstaPay can settle after the client_secret window, and
        //     status is advisory — idempotency is the unique gateway txn id, not the status.
        if (intent.Status is PaymentIntentStatus.Paid or PaymentIntentStatus.Refunded)
            return WebhookProcessResult.Duplicate;

        return await CreditAsync(intent, result, ct);
    }

    private async Task<WebhookProcessResult> CreditAsync(
        PaymentIntent intent, GatewayCallbackResult result, CancellationToken ct)
    {
        var transaction = new PaymentTransaction
        {
            TenantId = intent.TenantId,
            StudentId = intent.StudentId,
            StudentSubscriptionId = intent.StudentSubscriptionId,
            LessonId = intent.LessonId,
            Amount = result.AmountCents / 100m,
            CurrencyCode = intent.CurrencyCode,
            PaymentDateUtc = clock.UtcNow,
            PaymentMethod = $"Paymob:{result.SourceSubType ?? result.SourceType ?? "online"}",
            ReferenceNumber = result.GatewayTransactionId,
            GatewayTransactionId = result.GatewayTransactionId,
            PaymentIntentId = intent.Id
        };
        db.PaymentTransactions.Add(transaction);

        intent.Status = PaymentIntentStatus.Paid;
        intent.PaidAtUtc = clock.UtcNow;
        intent.PaymentTransactionId = transaction.Id;
        intent.Method = MapMethod(result.SourceSubType);

        db.PaymentGatewayEvents.Add(BuildEvent(intent, result, PaymentEventOutcome.Credited, transaction.Id));

        // A lesson purchase enrolls the student in the same save as the credit: paid means open.
        if (intent.LessonId is { } lessonId)
            await EnrollAsync(intent, lessonId, transaction, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery (or the reconciliation job) won the race and already credited —
            // the unique index on GatewayTransactionId / (Provider, GatewayTransactionId) collided.
            db.ChangeTracker.Clear();
            return WebhookProcessResult.Duplicate;
        }

        // Receipt is best-effort: a messaging hiccup must never undo a committed payment.
        try
        {
            await notifications.SendPaymentReceiptAsync(
                intent.StudentId, transaction.Amount, intent.CurrencyCode, result.GatewayTransactionId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Payment receipt notification failed for intent {IntentId}", intent.Id);
        }
        return WebhookProcessResult.Credited;
    }

    /// <summary>Starts or renews the student's enrollment in the lesson they just paid for.</summary>
    private async Task EnrollAsync(PaymentIntent intent, Guid lessonId, PaymentTransaction transaction, CancellationToken ct)
    {
        // The window is the lesson's current one; a since-deleted lesson still honours the payment.
        var accessDays = await db.Lessons.IgnoreQueryFilters()
            .Where(l => l.Id == lessonId)
            .Select(l => l.AccessDays)
            .FirstOrDefaultAsync(ct);
        var enrollment = await db.LessonEnrollments
            .FirstOrDefaultAsync(e => e.LessonId == lessonId && e.StudentId == intent.StudentId, ct);
        if (enrollment is null)
        {
            enrollment = new LessonEnrollment
            {
                TenantId = intent.TenantId, LessonId = lessonId, StudentId = intent.StudentId
            };
            db.LessonEnrollments.Add(enrollment);
        }
        enrollment.Grant(LessonEnrollmentSource.Online, accessDays, clock.UtcNow);
        enrollment.AmountPaid = transaction.Amount;
        enrollment.PaymentTransactionId = transaction.Id;
    }

    private async Task<WebhookProcessResult> RecordReversalAsync(
        PaymentIntent intent, GatewayCallbackResult result, CancellationToken ct)
    {
        // A compensating NEGATIVE transaction. Its own (distinct) gateway txn id keeps it clear of
        // the credit-row unique indexes, so the reversal persists AND re-locks gating (net paid drops).
        var reversal = new PaymentTransaction
        {
            TenantId = intent.TenantId,
            StudentId = intent.StudentId,
            StudentSubscriptionId = intent.StudentSubscriptionId,
            LessonId = intent.LessonId,
            Amount = -(result.AmountCents / 100m),
            CurrencyCode = intent.CurrencyCode,
            PaymentDateUtc = clock.UtcNow,
            PaymentMethod = result.Kind == GatewayCallbackKind.Void ? "Paymob:void" : "Paymob:refund",
            ReferenceNumber = result.GatewayTransactionId,
            GatewayTransactionId = result.GatewayTransactionId,
            PaymentIntentId = intent.Id
        };
        db.PaymentTransactions.Add(reversal);

        intent.Status = PaymentIntentStatus.Refunded;

        // A refunded lesson purchase closes the lesson again.
        if (intent.PaymentTransactionId is { } creditId)
        {
            var bought = await db.LessonEnrollments
                .FirstOrDefaultAsync(e => e.PaymentTransactionId == creditId && e.RevokedAtUtc == null, ct);
            if (bought is not null) bought.RevokedAtUtc = clock.UtcNow;
        }

        db.PaymentGatewayEvents.Add(BuildEvent(intent, result,
            result.Kind == GatewayCallbackKind.Void ? PaymentEventOutcome.Void : PaymentEventOutcome.Refund,
            reversal.Id));

        logger.LogWarning("Paymob {Kind} recorded for intent {IntentId} (student {StudentId})",
            result.Kind, intent.Id, intent.StudentId);

        try
        {
            await db.SaveChangesAsync(ct);
            return WebhookProcessResult.Reversed;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return WebhookProcessResult.Duplicate;
        }
    }

    private async Task<WebhookProcessResult> RecordMismatchAsync(
        PaymentIntent intent, GatewayCallbackResult result, string reason, CancellationToken ct)
    {
        // The payer's money may already be captured but the callback doesn't match the intent —
        // alert (never silently strand it), record, but DO NOT credit. Ack 200 to stop retries.
        logger.LogWarning("Paymob callback mismatch for intent {IntentId}: {Reason} (txn {TxnId})",
            intent.Id, reason, result.GatewayTransactionId);
        var outcome = string.Equals(result.CurrencyCode, intent.CurrencyCode, StringComparison.OrdinalIgnoreCase)
            ? PaymentEventOutcome.AmountMismatch
            : PaymentEventOutcome.CurrencyMismatch;
        await RecordEventAsync(intent, result, outcome, ct);
        return WebhookProcessResult.Mismatch;
    }

    private async Task RecordEventAsync(
        PaymentIntent intent, GatewayCallbackResult result, PaymentEventOutcome outcome, CancellationToken ct)
    {
        db.PaymentGatewayEvents.Add(BuildEvent(intent, result, outcome, resultingTransactionId: null));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); } // racing duplicate — the row exists
    }

    private PaymentGatewayEvent BuildEvent(
        PaymentIntent intent, GatewayCallbackResult result, PaymentEventOutcome outcome, Guid? resultingTransactionId) => new()
    {
        TenantId = intent.TenantId,
        PaymentIntentId = intent.Id,
        Provider = PaymentProvider.Paymob,
        GatewayTransactionId = result.GatewayTransactionId,
        GatewayOrderId = result.GatewayOrderId,
        RawType = result.Kind.ToString(),
        HmacValid = true,
        Success = result.Success,
        Pending = result.Pending,
        IsRefunded = result.IsRefunded,
        IsVoided = result.IsVoided,
        AmountCents = result.AmountCents,
        CurrencyCode = result.CurrencyCode,
        Outcome = outcome,
        ResultingPaymentTransactionId = resultingTransactionId,
        ReceivedAtUtc = clock.UtcNow,
        ProcessedAtUtc = clock.UtcNow
    };

    private static OnlinePaymentMethod? MapMethod(string? subType) => subType?.ToLowerInvariant() switch
    {
        "wallet" => OnlinePaymentMethod.Wallet,
        "card" => OnlinePaymentMethod.Card,
        "instapay" => OnlinePaymentMethod.InstaPay,
        "meeza" => OnlinePaymentMethod.Meeza,
        _ => null
    };
}
