using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Kashier callback endpoints. Both are anonymous by design: the webhook is authenticated ONLY by its
/// signature (verified inside the service), and the browser return is UI-only and NEVER credits.
/// </summary>
[ApiController]
[Route("api/v1/payments/kashier")]
[AllowAnonymous]
public sealed class KashierCallbacksController(
    IKashierWebhookService webhookService,
    IOptions<AppOptions> appOptions) : ControllerBase
{
    /// <summary>Authoritative server-to-server event. 401 on a bad signature, 409 for an event already
    /// processed (Kashier's documented contract), 200 for everything else.</summary>
    [HttpPost("webhook")]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Webhook(
        [FromHeader(Name = "x-kashier-signature")] string? signature, CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        return await webhookService.ProcessCallbackAsync(rawBody, signature, ct) switch
        {
            WebhookProcessResult.SignatureInvalid => Unauthorized(),
            WebhookProcessResult.Duplicate => Conflict(),
            _ => Ok()
        };
    }

    /// <summary>Browser redirect target. Spoofable — whatever Kashier appended is ignored; the SPA
    /// page polls the real (webhook-set) status by our own reference.</summary>
    [HttpGet("return/{reference}")]
    public IActionResult Return(string reference) =>
        Redirect($"{appOptions.Value.PublicWebUrl.TrimEnd('/')}/pay/return?reference={Uri.EscapeDataString(reference)}");
}
