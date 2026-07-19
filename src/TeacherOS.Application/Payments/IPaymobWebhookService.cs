namespace TeacherOS.Application.Payments;

/// <summary>Outcome of processing one inbound processed-callback, mapped to an HTTP status by the
/// controller: everything except a signature/shape failure returns 200 so Paymob stops retrying.</summary>
public enum WebhookProcessResult
{
    /// <summary>A verified success created exactly one PaymentTransaction.</summary>
    Credited = 1,
    /// <summary>Already processed (same gateway txn id / intent already Paid) — no double credit.</summary>
    Duplicate = 2,
    /// <summary>No matching intent for the reference — nothing to credit.</summary>
    IntentNotFound = 3,
    /// <summary>Amount/currency/order/integration reconciliation failed — captured but NOT credited.</summary>
    Mismatch = 4,
    /// <summary>A verified refund/void reversal was recorded (gating re-locks).</summary>
    Reversed = 5,
    /// <summary>Not a terminal success yet (async wallet/InstaPay still pending) — reconciliation will settle it.</summary>
    Pending = 6,
    /// <summary>A verified failed transaction — recorded, not credited.</summary>
    Failed = 7,
    /// <summary>HMAC/shape verification failed — the ONLY non-200 outcome (401/400).</summary>
    SignatureInvalid = 8
}

public interface IPaymobWebhookService
{
    /// <summary>Authenticates (HMAC), reconciles against the stored intent, and idempotently credits.
    /// <paramref name="rawBody"/> is the exact processed-callback JSON; <paramref name="receivedHmac"/>
    /// is the ?hmac= query value.</summary>
    Task<WebhookProcessResult> ProcessProcessedCallbackAsync(string rawBody, string? receivedHmac, CancellationToken ct = default);
}
