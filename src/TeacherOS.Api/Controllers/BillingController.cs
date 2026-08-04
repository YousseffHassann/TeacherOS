using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// The center's platform subscription: status, online renewal, and the Paymob callbacks for the
/// PLATFORM's own merchant account. Exempt from the subscription gate so an expired center can
/// still see its state and pay.
/// </summary>
[ApiController]
[Route("api/v1/billing")]
public sealed class BillingController(
    IPlatformBillingService billingService,
    IOptions<AppOptions> appOptions) : ControllerBase
{
    [HttpGet("subscription")]
    [Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
    public async Task<ActionResult<TenantSubscriptionDto>> GetSubscription(CancellationToken ct) =>
        Ok(await billingService.GetMySubscriptionAsync(ct));

    /// <summary>Starts a hosted-checkout payment for one month of the center's fee.</summary>
    [HttpPost("checkout")]
    [Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
    public async Task<ActionResult<PlatformCheckoutDto>> CreateCheckout(CancellationToken ct) =>
        Ok(await billingService.CreateCheckoutAsync(ct));

    /// <summary>Paymob "Transaction Processed" callback for platform payments. Anonymous by
    /// design — HMAC (verified in the service) is the sole authenticator.</summary>
    [HttpPost("paymob/webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> PaymobWebhook(
        [FromQuery] string? hmac,
        [FromServices] IPlatformBillingWebhookService webhookService,
        CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        var result = await webhookService.ProcessCallbackAsync(rawBody, hmac, ct);
        return result == WebhookProcessResult.SignatureInvalid
            ? Unauthorized()
            : Ok(new { status = result.ToString() });
    }

    /// <summary>Browser redirect target after checkout — UI only, credits nothing.</summary>
    [HttpGet("paymob/return")]
    [AllowAnonymous]
    public IActionResult PaymobReturn([FromQuery] string? reference)
    {
        var baseUrl = appOptions.Value.PublicWebUrl.TrimEnd('/');
        return Redirect($"{baseUrl}/billing?reference={Uri.EscapeDataString(reference ?? string.Empty)}");
    }
}
