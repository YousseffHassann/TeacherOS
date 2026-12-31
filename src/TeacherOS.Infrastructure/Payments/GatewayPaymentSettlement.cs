using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// What happens to an ALREADY AUTHENTICATED gateway result, for every provider: reconcile it against
/// the server-stored intent, dedupe it, and credit (or reverse) exactly once. Callers must have
/// verified the signature — or fetched the result from the gateway themselves — before coming here.
/// </summary>
public sealed class GatewayPaymentSettlement(
    AppDbContext db,
    IExecutionContextOverride executionContext,
    Application.Notifications.INotificationService notifications,
    IClock clock,
    ILogger<GatewayPaymentSettlement> logger)
{
    /// <param name="allowedIntegrationIds">Paymob only: the tenant's own integrations. Empty = not checked.</param>
    public async Task<WebhookProcessResult> SettleAsync(
        PaymentIntent intent, GatewayCallbackResult result,
        IReadOnlyCollection<int> allowedIntegrationIds, CancellationToken ct = default)
    {
        // 1. Re-scope every write to the resolved tenant (empty roles → BypassTenantScope stays
        //    false → strict tenant isolation), exactly like a Hangfire job.
        executionContext.Set(intent.TenantId, userId: null, roles: []);

        // 2. Idempotency: a FINAL outcome already recorded for this transaction is a no-op. Pending
        //    and Failed are not final — a wallet or kiosk payment reports "pending" first and then
        //    "paid" under the same transaction id, and that second message carries the money.
        var known = await db.PaymentGatewayEvents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Provider == intent.Provider && e.GatewayTransactionId == result.GatewayTransactionId, ct);
        if (known is not null && known.Outcome is not (PaymentEventOutcome.Pending or PaymentEventOutcome.Failed))
            return WebhookProcessResult.Duplicate;

        // 3. Bind the SIGNED gateway order id to the stored intent (defeats cross-intent retargeting
        //    via Paymob's unsigned merchant_order_id). Enforced whenever the intent captured it.
        if (!string.IsNullOrEmpty(intent.GatewayOrderId)
            && !string.Equals(intent.GatewayOrderId, result.GatewayOrderId, StringComparison.Ordinal))
            return await RecordMismatchAsync(intent, result, known, "order id does not match the intent", ct);

        // 4. Reversals arrive as follow-up callbacks on a prior credit.
        if (result.Kind is not GatewayCallbackKind.Payment)
            return await ReverseAsync(intent, result, known, ct);

        // 5. Anti-tamper: credit ONLY the server-stored intended amount; reconcile the callback.
        if (result.AmountCents != intent.IntendedAmountCents
            || !string.Equals(result.CurrencyCode, intent.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            return await RecordMismatchAsync(intent, result, known, "amount/currency does not match the intent", ct);

        // 6. The transaction must belong to one of THIS tenant's configured integrations.
        if (allowedIntegrationIds.Count > 0 && !allowedIntegrationIds.Contains(result.IntegrationId))
            return await RecordMismatchAsync(intent, result, known, "integration id is not configured for this tenant", ct);

        // 7. Not a terminal success yet: async methods stay pending until a later callback.
        if (result.Pending)
        {
            await RecordEventAsync(intent, result, known, PaymentEventOutcome.Pending, ct);
            return WebhookProcessResult.Pending;
        }
        if (!result.Success)
        {
            await RecordEventAsync(intent, result, known, PaymentEventOutcome.Failed, ct);
            return WebhookProcessResult.Failed;
        }

        // 8. Money must actually be CAPTURED — an authorization-only event is not a payment.
        if (result.IsAuth && !result.IsCapture && !result.IsStandalonePayment)
        {
            await RecordEventAsync(intent, result, known, PaymentEventOutcome.Pending, ct);
            return WebhookProcessResult.Pending;
        }

        // 9. Idempotent credit. Already terminal (Paid/Refunded) → no-op. An Expired intent is still
        //    credited: async methods can settle after the checkout window, and status is advisory —
        //    idempotency is the unique gateway txn id, not the status.
        if (intent.Status is PaymentIntentStatus.Paid or PaymentIntentStatus.Refunded)
            return WebhookProcessResult.Duplicate;

        return await CreditAsync(intent, result, known, ct);
    }

    private async Task<WebhookProcessResult> CreditAsync(
        PaymentIntent intent, GatewayCallbackResult result, PaymentGatewayEvent? known, CancellationToken ct)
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
            PaymentMethod = $"{intent.Provider}:{result.SourceSubType ?? result.SourceType ?? "online"}",
            ReferenceNumber = result.GatewayTransactionId,
            GatewayTransactionId = result.GatewayTransactionId,
            PaymentIntentId = intent.Id
        };
        db.PaymentTransactions.Add(transaction);

        intent.Status = PaymentIntentStatus.Paid;
        intent.PaidAtUtc = clock.UtcNow;
        intent.PaymentTransactionId = transaction.Id;
        intent.Method = MapMethod(result.SourceSubType ?? result.SourceType) ?? intent.Method;

        UpsertEvent(intent, result, known, PaymentEventOutcome.Credited, transaction.Id);

        // A lesson purchase enrolls the student in the same save as the credit: paid means open.
        if (intent.LessonId is { } lessonId)
            await EnrollAsync(intent, lessonId, transaction, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Usually a concurrent delivery (or the reconciliation job) that won the race: the
            // unique indexes collided and the credit exists. Anything else is a real failure, and
            // answering "duplicate" would tell the gateway to stop retrying an uncredited payment.
            db.ChangeTracker.Clear();
            if (!await db.PaymentTransactions.IgnoreQueryFilters()
                    .AnyAsync(t => t.PaymentIntentId == intent.Id && t.Amount > 0, ct))
                throw;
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

    private async Task<WebhookProcessResult> ReverseAsync(
        PaymentIntent intent, GatewayCallbackResult result, PaymentGatewayEvent? known, CancellationToken ct)
    {
        // A refund that was declined, or is still being processed, has moved no money.
        if (!result.Success || result.Pending)
        {
            await RecordEventAsync(intent, result, known,
                result.Pending ? PaymentEventOutcome.Pending : PaymentEventOutcome.Failed, ct);
            return result.Pending ? WebhookProcessResult.Pending : WebhookProcessResult.Failed;
        }

        // Nothing was ever credited (e.g. an abandoned attempt that got voided): a negative row here
        // would charge the student for money they never paid.
        if (intent.PaymentTransactionId is null)
        {
            logger.LogWarning("{Provider} {Kind} for intent {IntentId}, which has no credit to reverse",
                intent.Provider, result.Kind, intent.Id);
            await RecordEventAsync(intent, result, known,
                result.Kind == GatewayCallbackKind.Void ? PaymentEventOutcome.Void : PaymentEventOutcome.Refund, ct);
            return WebhookProcessResult.Mismatch;
        }

        // A compensating NEGATIVE transaction. Its own (distinct) gateway txn id keeps it clear of
        // the credit-row unique indexes, so the reversal persists AND re-locks gating (net paid drops).
        var isVoid = result.Kind == GatewayCallbackKind.Void;
        var reversal = new PaymentTransaction
        {
            TenantId = intent.TenantId,
            StudentId = intent.StudentId,
            StudentSubscriptionId = intent.StudentSubscriptionId,
            LessonId = intent.LessonId,
            Amount = -(result.AmountCents / 100m),
            CurrencyCode = intent.CurrencyCode,
            PaymentDateUtc = clock.UtcNow,
            PaymentMethod = $"{intent.Provider}:{(isVoid ? "void" : "refund")}",
            ReferenceNumber = result.GatewayTransactionId,
            GatewayTransactionId = result.GatewayTransactionId,
            PaymentIntentId = intent.Id
        };
        db.PaymentTransactions.Add(reversal);

        // Part of the money back leaves the purchase standing; all of it back undoes the purchase.
        if (result.Kind != GatewayCallbackKind.PartialRefund)
        {
            intent.Status = PaymentIntentStatus.Refunded;

            // A refunded lesson purchase closes the lesson again.
            var bought = await db.LessonEnrollments
                .FirstOrDefaultAsync(e => e.PaymentTransactionId == intent.PaymentTransactionId && e.RevokedAtUtc == null, ct);
            if (bought is not null) bought.RevokedAtUtc = clock.UtcNow;
        }

        UpsertEvent(intent, result, known,
            isVoid ? PaymentEventOutcome.Void : PaymentEventOutcome.Refund, reversal.Id);

        logger.LogWarning("{Provider} {Kind} recorded for intent {IntentId} (student {StudentId})",
            intent.Provider, result.Kind, intent.Id, intent.StudentId);

        try
        {
            await db.SaveChangesAsync(ct);
            return WebhookProcessResult.Reversed;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (!await db.PaymentTransactions.IgnoreQueryFilters()
                    .AnyAsync(t => t.GatewayTransactionId == result.GatewayTransactionId, ct))
                throw;
            return WebhookProcessResult.Duplicate;
        }
    }

    private async Task<WebhookProcessResult> RecordMismatchAsync(
        PaymentIntent intent, GatewayCallbackResult result, PaymentGatewayEvent? known, string reason, CancellationToken ct)
    {
        // The payer's money may already be captured but the callback doesn't match the intent —
        // alert (never silently strand it), record, but DO NOT credit. Ack 200 to stop retries.
        logger.LogWarning("{Provider} callback mismatch for intent {IntentId}: {Reason} (txn {TxnId})",
            intent.Provider, intent.Id, reason, result.GatewayTransactionId);
        var outcome = string.Equals(result.CurrencyCode, intent.CurrencyCode, StringComparison.OrdinalIgnoreCase)
            ? PaymentEventOutcome.AmountMismatch
            : PaymentEventOutcome.CurrencyMismatch;
        await RecordEventAsync(intent, result, known, outcome, ct);
        return WebhookProcessResult.Mismatch;
    }

    private async Task RecordEventAsync(
        PaymentIntent intent, GatewayCallbackResult result, PaymentGatewayEvent? known,
        PaymentEventOutcome outcome, CancellationToken ct)
    {
        UpsertEvent(intent, result, known, outcome, resultingTransactionId: null);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); } // racing duplicate — the row exists
    }

    /// <summary>One ledger row per gateway transaction: a non-final one moves on to its new outcome.</summary>
    private void UpsertEvent(
        PaymentIntent intent, GatewayCallbackResult result, PaymentGatewayEvent? known,
        PaymentEventOutcome outcome, Guid? resultingTransactionId)
    {
        var row = known;
        if (row is null)
        {
            row = new PaymentGatewayEvent
            {
                TenantId = intent.TenantId,
                PaymentIntentId = intent.Id,
                Provider = intent.Provider,
                GatewayTransactionId = result.GatewayTransactionId,
                ReceivedAtUtc = clock.UtcNow
            };
            db.PaymentGatewayEvents.Add(row);
        }
        row.GatewayOrderId = result.GatewayOrderId;
        row.RawType = result.Kind.ToString();
        row.HmacValid = true;
        row.Success = result.Success;
        row.Pending = result.Pending;
        row.IsRefunded = result.IsRefunded;
        row.IsVoided = result.IsVoided;
        row.AmountCents = result.AmountCents;
        row.CurrencyCode = result.CurrencyCode;
        row.Outcome = outcome;
        row.ResultingPaymentTransactionId = resultingTransactionId;
        row.ProcessedAtUtc = clock.UtcNow;
    }

    private static OnlinePaymentMethod? MapMethod(string? source) => source?.ToLowerInvariant() switch
    {
        "wallet" => OnlinePaymentMethod.Wallet,
        "card" => OnlinePaymentMethod.Card,
        "instapay" => OnlinePaymentMethod.InstaPay,
        "meeza" => OnlinePaymentMethod.Meeza,
        "basata" => OnlinePaymentMethod.Kiosk,
        _ => null
    };
}
