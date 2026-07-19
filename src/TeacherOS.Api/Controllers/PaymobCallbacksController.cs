using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Paymob callback endpoints. Both are anonymous by design: the processed callback is authenticated
/// ONLY by HMAC (verified inside the service), and the browser return is UI-only and NEVER credits.
/// </summary>
[ApiController]
[Route("api/v1/payments/paymob")]
[AllowAnonymous]
public sealed class PaymobCallbacksController(
    IPaymobWebhookService webhookService,
    IOptions<AppOptions> appOptions) : ControllerBase
{
    /// <summary>Authoritative server-to-server "Transaction Processed" callback. Returns 200 for
    /// everything except a signature/shape failure (so Paymob stops retrying); 401 on bad HMAC.</summary>
    [HttpPost("webhook")]
    public async Task<IActionResult> Processed([FromQuery] string? hmac, CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        var result = await webhookService.ProcessProcessedCallbackAsync(rawBody, hmac, ct);
        return result == WebhookProcessResult.SignatureInvalid
            ? Unauthorized()
            : Ok(new { status = result.ToString() });
    }

    /// <summary>Browser redirect target (redirection_url). Spoofable — shows status only, credits
    /// nothing. Bounces to the SPA result page, which polls the real (webhook-set) status.</summary>
    [HttpGet("return")]
    public IActionResult Return([FromQuery] string? reference)
    {
        var baseUrl = appOptions.Value.PublicWebUrl.TrimEnd('/');
        return Redirect($"{baseUrl}/pay/return?reference={Uri.EscapeDataString(reference ?? string.Empty)}");
    }
}
