using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Per-center Kashier onboarding, alongside <see cref="PaymobSettingsController"/>. Keys are encrypted
/// at rest and reads are always masked. PlatformAdmin is intentionally excluded.
/// </summary>
[ApiController]
[Route("api/v1/settings/kashier")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class KashierSettingsController(IKashierConfigService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<KashierSettingsDto>> Status(CancellationToken ct) =>
        Ok(await service.GetStatusAsync(ct));

    [HttpPut]
    public async Task<ActionResult<KashierSettingsDto>> Save(SaveKashierSettingsRequest request, CancellationToken ct) =>
        Ok(await service.SaveAsync(request, ct));

    [HttpDelete]
    public async Task<IActionResult> Clear([FromQuery] PaymentEnvironment environment, CancellationToken ct)
    {
        await service.ClearAsync(environment, ct);
        return NoContent();
    }
}
