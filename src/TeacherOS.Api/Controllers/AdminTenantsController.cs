using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/admin/tenants")]
[Authorize(Roles = RoleNames.PlatformAdmin)]
public sealed class AdminTenantsController(ITenantAdminService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TenantAdminListItemDto>>> List(
        [FromQuery] TenantApprovalStatus? status, CancellationToken ct) =>
        Ok(await service.ListAsync(status, ct));

    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct)
    {
        await service.ApproveAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        await service.RejectAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
    {
        await service.DeactivateAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/reactivate")]
    public async Task<IActionResult> Reactivate(Guid id, CancellationToken ct)
    {
        await service.ReactivateAsync(id, ct);
        return NoContent();
    }

    /// <summary>Flips the per-center NexusWa pilot flag. Body gateway: "NexusWa" moves the
    /// center onto the pilot, "WaPilot" or null restores the classic path untouched. An
    /// optional nexusWaInstanceId attaches an instance that already exists on NexusWa.</summary>
    [HttpPut("{id:guid}/whatsapp-gateway")]
    public async Task<IActionResult> SetWhatsAppGateway(
        Guid id, SetTenantWhatsAppGatewayRequest request, CancellationToken ct)
    {
        await service.SetWhatsAppGatewayAsync(id, request.Gateway, request.NexusWaInstanceId, ct);
        return NoContent();
    }

    /// <summary>Lets the center broadcast live lessons through the protected streaming
    /// provider (billed to the platform), or takes it away; YouTube links work either way.</summary>
    [HttpPut("{id:guid}/protected-live")]
    public async Task<IActionResult> SetProtectedLive(
        Guid id, SetTenantProtectedLiveRequest request, CancellationToken ct)
    {
        await service.SetProtectedLiveAsync(id, request.Enabled, ct);
        return NoContent();
    }

    // --- Platform billing ---

    /// <summary>Records a manual subscription payment (InstaPay/wallet/bank) and extends the
    /// center's paid period by the given months.</summary>
    [HttpPost("{id:guid}/billing/payments")]
    public async Task<ActionResult<TenantSubscriptionDto>> RecordPayment(
        Guid id, RecordPlatformPaymentRequest request,
        [FromServices] IPlatformBillingService billingService, CancellationToken ct) =>
        Ok(await billingService.RecordManualPaymentAsync(id, request, ct));

    /// <summary>Sets the center's monthly price; null reverts to the platform default.</summary>
    [HttpPut("{id:guid}/billing/price")]
    public async Task<IActionResult> SetPrice(
        Guid id, SetTenantPriceRequest request,
        [FromServices] IPlatformBillingService billingService, CancellationToken ct)
    {
        await billingService.SetPriceAsync(id, request, ct);
        return NoContent();
    }
}
