using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Notifications;

/// <summary>
/// A recipient who opted out of WhatsApp messages sent through NexusWa. NexusWa enforces
/// opt-out platform-side (a send returns 403 contacts.opted_out, and retrying is exactly
/// the behaviour the platform exists to prevent); this row is TeacherOS's own record so the
/// pilot gateway stops targeting the number at all instead of collecting 403s. NexusWa is
/// authoritative: rows are only ever written from its signals, never invented locally, and
/// clearing one does not clear the platform-side state.
/// </summary>
public class WhatsAppOptOut : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }

    /// <summary>Normalized digits-only number, the same form the senders are given.</summary>
    public required string PhoneDigits { get; set; }

    /// <summary>Where the signal came from: "send" (403 on a send) or "webhook".</summary>
    public required string Source { get; set; }
}

/// <summary>
/// Processed NexusWa webhook envelope ids. Delivery is at-least-once, so the handler
/// dedupes on the envelope id; the unique index on <see cref="EventId"/> is the arbiter
/// when two deliveries race. Stores the payload's SHA-256 hex — never the payload itself,
/// which can carry message content and phone numbers.
/// </summary>
public class NexusWaWebhookEvent : AuditableEntity
{
    /// <summary>The envelope "id" field — NexusWa's delivery-unique identifier.</summary>
    public required string EventId { get; set; }

    /// <summary>The envelope "event" field, e.g. "message.failed".</summary>
    public required string Event { get; set; }

    /// <summary>SHA-256 hex of the raw request body, for correlating without storing PII.</summary>
    public required string PayloadHash { get; set; }
}
