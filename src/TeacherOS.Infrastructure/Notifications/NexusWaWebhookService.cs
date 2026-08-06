using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Notifications;
using TeacherOS.Infrastructure.Persistence;
using TeacherOS.Infrastructure.WhatsApp;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// NexusWa webhook trust boundary, ordered like the Paymob one:
/// authenticate the raw body first, then the replay window, then dedupe on the envelope
/// id (delivery is at-least-once; the unique index is the arbiter when two deliveries
/// race), and only then react. Reactions are deliberately thin — message status and
/// instance state are observability for the pilot, and the one state-changing signal is
/// an opt-out, which NexusWa owns authoritatively and TeacherOS only mirrors.
/// </summary>
public sealed class NexusWaWebhookService(
    AppDbContext db,
    IOptions<NexusWaOptions> options,
    IWhatsAppOptOutStore optOuts,
    IClock clock,
    ILogger<NexusWaWebhookService> logger) : INexusWaWebhookService
{
    public async Task<NexusWaWebhookResult> ProcessAsync(
        string rawBody, string? signatureHeader, string? timestampHeader, CancellationToken ct = default)
    {
        // 1. Authenticate before reading a single field. Fails closed when no secret is
        //    configured, and in constant time when one is.
        if (!NexusWaSignature.Verify(signatureHeader, timestampHeader, rawBody, options.Value.WebhookSecret))
            return NexusWaWebhookResult.SignatureInvalid;

        // 2. Replay window: NexusWa re-signs every delivery attempt, so an old timestamp
        //    is a replay, not a retry.
        if (!NexusWaSignature.IsTimestampFresh(timestampHeader, clock.UtcNow))
            return NexusWaWebhookResult.StaleTimestamp;

        // 3. The envelope: { id, event, createdAt, tenantId, data }.
        string eventId, eventType;
        JsonElement data;
        try
        {
            using var json = JsonDocument.Parse(rawBody);
            var root = json.RootElement;
            var id = root.TryGetProperty("id", out var i) ? i.GetString() : null;
            var ev = root.TryGetProperty("event", out var e) ? e.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(ev))
            {
                logger.LogWarning("NexusWa webhook: authentic but incomplete envelope; ignored");
                return NexusWaWebhookResult.Malformed;
            }
            (eventId, eventType) = (id, ev);
            data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object
                ? d.Clone() : default;
        }
        catch (JsonException)
        {
            logger.LogWarning("NexusWa webhook: authentic but unparseable body; ignored");
            return NexusWaWebhookResult.Malformed;
        }

        // 4. Dedupe: fast check first, unique index as the race arbiter.
        if (await db.NexusWaWebhookEvents.AnyAsync(e => e.EventId == eventId, ct))
            return NexusWaWebhookResult.Duplicate;
        db.NexusWaWebhookEvents.Add(new NexusWaWebhookEvent
        {
            EventId = eventId,
            Event = eventType,
            PayloadHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody))),
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return NexusWaWebhookResult.Duplicate;
        }

        await HandleAsync(eventType, data, ct);
        return NexusWaWebhookResult.Processed;
    }

    private async Task HandleAsync(string eventType, JsonElement data, CancellationToken ct)
    {
        var instanceId = StringOf(data, "instanceId");
        switch (eventType)
        {
            case "message.failed":
                var reason = StringOf(data, "failureReason");
                // The one signal that changes state: a send refused because the recipient
                // opted out. Mirror it so the pilot path stops targeting the number.
                if (reason is not null
                    && reason.Contains("opt", StringComparison.OrdinalIgnoreCase)
                    && instanceId is not null
                    && DigitsOf(StringOf(data, "to")) is { } phone)
                {
                    await optOuts.RecordAsync(instanceId, phone, "webhook", ct);
                    logger.LogWarning(
                        "NexusWa message failed on instance {Instance}: recipient opted out; recorded",
                        instanceId);
                }
                else
                {
                    logger.LogWarning("NexusWa message failed on instance {Instance}: {Reason}",
                        instanceId ?? "unknown", reason ?? "no reason");
                }
                break;

            case "instance.disconnected":
                logger.LogWarning(
                    "NexusWa instance {Instance} disconnected; the center must re-scan the QR in Account settings",
                    instanceId ?? "unknown");
                break;

            case "instance.connected":
                logger.LogInformation("NexusWa instance {Instance} connected", instanceId ?? "unknown");
                break;

            default:
                // message.sent/delivered/read, message.received, and anything NexusWa adds
                // later: TeacherOS tracks none of it yet (sends are best-effort booleans,
                // there is no WhatsApp inbox) — observability only.
                logger.LogInformation("NexusWa webhook event {Event} on instance {Instance}",
                    eventType, instanceId ?? "unknown");
                break;
        }
    }

    private static string? StringOf(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    /// <summary>"+201005550123" → "201005550123", the digits-only form every sender and
    /// the opt-out store use.</summary>
    private static string? DigitsOf(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }
}
