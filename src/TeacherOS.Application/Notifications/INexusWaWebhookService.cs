namespace TeacherOS.Application.Notifications;

/// <summary>How one NexusWa webhook delivery was disposed of. Only
/// <see cref="SignatureInvalid"/> and <see cref="StaleTimestamp"/> merit a non-2xx —
/// everything else answers 200 so NexusWa stops retrying a delivery we have dealt with.</summary>
public enum NexusWaWebhookResult
{
    Processed = 1,
    /// <summary>Envelope id seen before (delivery is at-least-once) — already handled.</summary>
    Duplicate = 2,
    SignatureInvalid = 3,
    StaleTimestamp = 4,
    /// <summary>Authentic but unparseable/incomplete; logged, not retried.</summary>
    Malformed = 5,
}

/// <summary>
/// Trust boundary for inbound NexusWa webhooks (<c>message.*</c>, <c>instance.*</c>):
/// verifies the HMAC over the raw body, enforces the replay window, dedupes on the
/// envelope id, then reacts to the few events TeacherOS cares about.
/// </summary>
public interface INexusWaWebhookService
{
    Task<NexusWaWebhookResult> ProcessAsync(
        string rawBody, string? signatureHeader, string? timestampHeader, CancellationToken ct = default);
}
