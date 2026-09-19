using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Api.Infrastructure;
using TeacherOS.Application.Auth;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Assistant accounts — helper logins the center owner creates for a secretary or co-worker.
/// Owner-only by policy: an assistant carries the Teacher role, so a role list alone would
/// let it create more assistants (the service repeats the check as a backstop).
/// </summary>
[ApiController]
[Route("api/v1/settings/assistants")]
[Authorize(Policy = AuthPolicies.CenterOwner)]
public sealed class AssistantAccountsController(IAssistantAccountService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AssistantAccountDto>>> GetAll(CancellationToken ct) =>
        Ok(await service.GetAllAsync(ct));

    [HttpPost]
    public async Task<ActionResult<AssistantAccountDto>> Create(CreateAssistantAccountRequest request, CancellationToken ct) =>
        Ok(await service.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AssistantAccountDto>> Update(Guid id, UpdateAssistantAccountRequest request, CancellationToken ct) =>
        Ok(await service.UpdateAsync(id, request, ct));

    [HttpPost("{id:guid}/activate")]
    public async Task<ActionResult<AssistantAccountDto>> Activate(Guid id, CancellationToken ct) =>
        Ok(await service.SetActiveAsync(id, true, ct));

    [HttpPost("{id:guid}/deactivate")]
    public async Task<ActionResult<AssistantAccountDto>> Deactivate(Guid id, CancellationToken ct) =>
        Ok(await service.SetActiveAsync(id, false, ct));

    /// <summary>Sets a temporary password the assistant must change on next login.</summary>
    [HttpPost("{id:guid}/reset-password")]
    public async Task<ActionResult<AssistantAccountDto>> ResetPassword(Guid id, ResetAssistantPasswordRequest request, CancellationToken ct) =>
        Ok(await service.ResetPasswordAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        await service.RemoveAsync(id, ct);
        return NoContent();
    }
}
