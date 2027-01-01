namespace TeacherOS.Application.Payments;

public interface IKashierWebhookService
{
    /// <summary>Authenticates a webhook (HMAC), reconciles it against the stored intent and idempotently
    /// credits it. <paramref name="receivedSignature"/> is the x-kashier-signature header.</summary>
    Task<WebhookProcessResult> ProcessCallbackAsync(string rawBody, string? receivedSignature, CancellationToken ct = default);

    /// <summary>Asks Kashier whether a pending payment was completed and, if so, settles it exactly as
    /// its webhook would have. Expires it once it is long past any chance of being paid.</summary>
    Task ReconcileAsync(Guid intentId, CancellationToken ct = default);
}
