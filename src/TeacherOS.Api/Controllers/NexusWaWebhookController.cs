using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Notifications;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Inbound NexusWa webhooks (message status, inbound messages, instance state).
/// Anonymous by design — the caller is the NexusWa platform, not a user, and every
/// request authenticates via the HMAC signature over the raw body; the service is the
/// trust boundary. 401 only for a bad signature or replay so NexusWa keeps retrying
/// genuine deliveries but stops on anything we have answered.
/// </summary>
[ApiController]
[Route("api/v1/whatsapp/nexuswa")]
[AllowAnonymous]
public sealed class NexusWaWebhookController(INexusWaWebhookService service) : ControllerBase
{
    [HttpPost("webhook")]
    [RequestSizeLimit(262_144)] // envelopes are small; don't buffer megabytes from strangers
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        // The signature covers the body exactly as sent, so it is read raw — model
        // binding would deserialize and lose the original bytes.
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        var result = await service.ProcessAsync(
            rawBody,
            Request.Headers["X-NexusWa-Signature"].FirstOrDefault(),
            Request.Headers["X-NexusWa-Timestamp"].FirstOrDefault(),
            ct);

        return result is NexusWaWebhookResult.SignatureInvalid or NexusWaWebhookResult.StaleTimestamp
            ? Unauthorized()
            : Ok(new { status = result.ToString() });
    }
}
