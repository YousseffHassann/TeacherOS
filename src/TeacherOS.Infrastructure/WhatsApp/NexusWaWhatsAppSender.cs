using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// WhatsApp via NexusWa, the pilot gateway behind the per-center
/// <c>Tenant.WhatsAppGateway</c> flag. The <c>idInstance</c> argument is the center's
/// NexusWa instance id; the per-call <c>apiToken</c> is ignored — NexusWa authenticates
/// with the server-level tenant API key, not per-instance tokens.
///
/// Like WaPilot, a true return means <em>accepted</em> (NexusWa answers 202 "Queued"),
/// not delivered. Refusals follow NexusWa's error table and are never blind-retried:
/// an opted-out recipient is recorded and skipped from then on — retrying an opt-out is
/// exactly the behaviour the platform exists to prevent — and quota/suspension refusals
/// are surfaced loudly because retrying cannot help until an operator acts.
///
/// Best-effort like every other channel: failures are logged and reported, never thrown.
/// </summary>
public sealed class NexusWaWhatsAppSender(
    NexusWaClient client,
    IWhatsAppOptOutStore optOuts,
    ILogger<NexusWaWhatsAppSender> logger) : IWhatsAppSender
{
    /// <summary>Always false: the pilot deliberately has no server-level fallback
    /// instance — only centers explicitly flagged onto NexusWa send through it.</summary>
    public bool IsConfigured => false;

    public Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default) =>
        Task.FromResult(false);

    public async Task<bool> SendAsync(
        string idInstance, string apiToken, string phoneDigits, string text, CancellationToken ct = default)
    {
        // NexusWa enforces opt-out platform-side; honouring our own record first just
        // stops the targeting at the source instead of collecting 403s.
        if (await optOuts.IsOptedOutAsync(idInstance, phoneDigits, ct))
        {
            logger.LogInformation("WhatsApp send to {Phone} skipped: recipient opted out", phoneDigits);
            return false;
        }

        var result = await client.SendTextAsync(idInstance, $"+{phoneDigits}", text, ct);
        if (result.Accepted) return true;

        switch (result.ErrorCode)
        {
            case "contacts.opted_out":
                // Never retry. Record it so this number is not targeted again.
                logger.LogWarning("WhatsApp send to {Phone} refused: recipient opted out; recorded",
                    phoneDigits);
                await optOuts.RecordAsync(idInstance, phoneDigits, "send", ct);
                break;
            case "quota.exceeded":
                logger.LogError(
                    "NexusWa monthly quota exhausted (instance {Instance}); sends will fail until it resets",
                    idInstance);
                break;
            case "tenant.suspended":
                logger.LogError(
                    "NexusWa tenant is suspended by a platform admin; all NexusWa sending is off");
                break;
            case "instance.not_connected":
                logger.LogWarning(
                    "NexusWa instance {Instance} is not linked; the center must re-scan the QR in Account settings",
                    idInstance);
                break;
            default:
                logger.LogWarning("WhatsApp send to {Phone} failed via NexusWa ({Status}, {Code})",
                    phoneDigits, result.StatusCode, result.ErrorCode ?? "no code");
                break;
        }
        return false;
    }

    public Task<WhatsAppInstanceState> GetInstanceStateAsync(
        string idInstance, string apiToken, CancellationToken ct = default) =>
        client.GetInstanceStateAsync(idInstance, ct);
}
