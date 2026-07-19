using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Per-center Paymob onboarding: the center connects its OWN merchant account so parents pay
/// tuition into it directly. Secrets are encrypted at rest and reads are always masked (last-4).
/// Teacher/CenterAdmin only — PlatformAdmin is intentionally excluded from a tenant's payment secrets.
/// </summary>
[ApiController]
[Route("api/v1/settings/paymob")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class PaymobSettingsController(IPaymobConfigService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PaymobSettingsDto>> Status(CancellationToken ct) =>
        Ok(await service.GetStatusAsync(ct));

    [HttpPut]
    public async Task<ActionResult<PaymobSettingsDto>> Save(SavePaymobSettingsRequest request, CancellationToken ct) =>
        Ok(await service.SaveAsync(request, ct));

    [HttpDelete]
    public async Task<IActionResult> Clear([FromQuery] PaymentEnvironment environment, CancellationToken ct)
    {
        await service.ClearAsync(environment, ct);
        return NoContent();
    }
}
