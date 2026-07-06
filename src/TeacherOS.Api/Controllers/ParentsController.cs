using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Parents;
using TeacherOS.Application.Portal;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/parents")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class ParentsController(IParentService parentService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ParentDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default) =>
        Ok(await parentService.GetPagedAsync(page, pageSize, search, ct));

    [HttpGet("{parentId:guid}")]
    public async Task<ActionResult<ParentDto>> GetById(Guid parentId, CancellationToken ct) =>
        Ok(await parentService.GetByIdAsync(parentId, ct));

    [HttpPost]
    public async Task<ActionResult<ParentDto>> Create(CreateParentRequest request, CancellationToken ct)
    {
        var parent = await parentService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { parentId = parent.Id }, parent);
    }

    [HttpPut("{parentId:guid}")]
    public async Task<ActionResult<ParentDto>> Update(Guid parentId, UpdateParentRequest request, CancellationToken ct) =>
        Ok(await parentService.UpdateAsync(parentId, request, ct));

    [HttpGet("{parentId:guid}/children")]
    public async Task<ActionResult<IReadOnlyList<ChildDto>>> GetChildren(Guid parentId, CancellationToken ct) =>
        Ok(await parentService.GetChildrenAsync(parentId, ct));

    // --- Portal account ---

    [HttpGet("{parentId:guid}/portal-account")]
    public async Task<ActionResult<PortalAccountDto>> GetPortalAccount(
        Guid parentId, [FromServices] IParentPortalService portalService, CancellationToken ct) =>
        Ok(await portalService.GetAccountStatusAsync(parentId, ct));

    [HttpPost("{parentId:guid}/portal-account")]
    public async Task<ActionResult<PortalAccountDto>> CreatePortalAccount(
        Guid parentId, CreatePortalAccountRequest request,
        [FromServices] IParentPortalService portalService, CancellationToken ct) =>
        Ok(await portalService.CreateAccountAsync(parentId, request, ct));
}
