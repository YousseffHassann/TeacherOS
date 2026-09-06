using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>Per-center WhatsApp linking (gateway instance + in-app pairing QR).</summary>
[ApiController]
[Route("api/v1/settings/whatsapp")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class WhatsAppSettingsController(IWhatsAppSettingsService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<WhatsAppSettingsDto>> Status(CancellationToken ct) =>
        Ok(await service.GetStatusAsync(ct));

    [HttpPut]
    public async Task<ActionResult<WhatsAppSettingsDto>> Save(SaveWhatsAppSettingsRequest request, CancellationToken ct) =>
        Ok(await service.SaveAsync(request, ct));

    [HttpDelete]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        await service.ClearAsync(ct);
        return NoContent();
    }

    /// <summary>The teacher's own choice between the paste-credentials gateway (WaPilot)
    /// and the scan-a-QR gateway (NexusWa). The other gateway's link is kept, not cleared.</summary>
    [HttpPut("gateway")]
    public async Task<ActionResult<WhatsAppSettingsDto>> SetGateway(
        SetWhatsAppGatewayRequest request, CancellationToken ct) =>
        Ok(await service.SetGatewayAsync(request.Gateway, ct));
}
