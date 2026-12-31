using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Payments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Payer-facing online payments. [Authorize] admits any authenticated user; the per-student
/// authorization (student → self, parent → linked child, teacher/center-admin → own tenant,
/// platform-admin → refused) is enforced inside <see cref="IOnlinePaymentService"/>.
/// </summary>
[ApiController]
[Route("api/v1/portal/payments")]
[Authorize]
public sealed class PortalPaymentsController(IOnlinePaymentService service) : ControllerBase
{
    /// <summary>Name + server-computed outstanding balance + whether the center accepts online pay.</summary>
    [HttpGet("context")]
    public async Task<ActionResult<PayableContextDto>> Context([FromQuery] Guid? studentId, CancellationToken ct) =>
        Ok(await service.GetPayableContextAsync(studentId, ct));

    /// <summary>The ways to pay (tuition, or one lesson when lessonId is given) and any unpaid kiosk code.</summary>
    [HttpGet("options")]
    public async Task<ActionResult<PayerPaymentOptionsDto>> Options(
        [FromQuery] Guid? studentId, [FromQuery] Guid? lessonId, CancellationToken ct) =>
        Ok(await service.GetPaymentOptionsAsync(studentId, lessonId, ct));

    /// <summary>Starts a payment of the whole outstanding balance on the chosen channel; returns the
    /// gateway's checkout URL, or none for a kiosk code (read it from the status endpoint).</summary>
    [HttpPost("create-intent")]
    public async Task<ActionResult<PaymentInitiationDto>> CreateIntent(CreateCheckoutRequest request, CancellationToken ct) =>
        Ok(await service.CreateCheckoutAsync(request, ct));

    /// <summary>Polls the webhook-set status of a checkout (never credits).</summary>
    [HttpGet("{reference}/status")]
    public async Task<ActionResult<PaymentStatusDto>> Status(string reference, CancellationToken ct) =>
        Ok(await service.GetStatusAsync(reference, ct));

    /// <summary>Payment status, per-plan breakdown and transaction history for the payer's student.</summary>
    [HttpGet("history")]
    public async Task<ActionResult<PayerPaymentsDto>> History([FromQuery] Guid? studentId, CancellationToken ct) =>
        Ok(await service.GetPayerPaymentsAsync(studentId, ct));
}
