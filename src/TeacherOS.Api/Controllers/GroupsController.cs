using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Academics;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/groups")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class GroupsController(IGroupService groupService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<GroupDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? courseId = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default) =>
        Ok(await groupService.GetPagedAsync(page, pageSize, courseId, search, ct));

    [HttpGet("{groupId:guid}")]
    public async Task<ActionResult<GroupDto>> GetById(Guid groupId, CancellationToken ct) =>
        Ok(await groupService.GetByIdAsync(groupId, ct));

    [HttpPost]
    public async Task<ActionResult<GroupDto>> Create(CreateGroupRequest request, CancellationToken ct)
    {
        var group = await groupService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { groupId = group.Id }, group);
    }

    [HttpPut("{groupId:guid}")]
    public async Task<ActionResult<GroupDto>> Update(Guid groupId, UpdateGroupRequest request, CancellationToken ct) =>
        Ok(await groupService.UpdateAsync(groupId, request, ct));

    [HttpDelete("{groupId:guid}")]
    public async Task<IActionResult> Delete(Guid groupId, CancellationToken ct)
    {
        await groupService.DeleteAsync(groupId, ct);
        return NoContent();
    }

    // --- Enrollment ---

    [HttpGet("{groupId:guid}/students")]
    public async Task<ActionResult<IReadOnlyList<GroupStudentDto>>> GetStudents(Guid groupId, CancellationToken ct) =>
        Ok(await groupService.GetStudentsAsync(groupId, ct));

    [HttpPost("{groupId:guid}/students")]
    public async Task<ActionResult<EnrollStudentsResult>> EnrollStudents(
        Guid groupId, EnrollStudentsRequest request, CancellationToken ct) =>
        Ok(await groupService.EnrollStudentsAsync(groupId, request, ct));

    /// <summary>Marks the enrollment as dropped (history is preserved).</summary>
    [HttpDelete("{groupId:guid}/students/{studentId:guid}")]
    public async Task<IActionResult> RemoveStudent(Guid groupId, Guid studentId, CancellationToken ct)
    {
        await groupService.RemoveStudentAsync(groupId, studentId, ct);
        return NoContent();
    }
}
