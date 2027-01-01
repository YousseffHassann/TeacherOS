using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Arena;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/arena/challenges")]
[Authorize]
public sealed class ChallengesController(ChallengeService service) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    [HttpGet, Authorize(Roles = Staff + "," + RoleNames.Student)]
    public Task<ChallengeView[]> List(CancellationToken ct) => service.ListAsync(ct);

    [HttpPost, Authorize(Roles = Staff)]
    public async Task<IActionResult> Publish(PublishChallenge request, CancellationToken ct) =>
        Ok(new { id = await service.PublishAsync(request, ct) });

    [HttpPost("{id:guid}/close"), Authorize(Roles = Staff)]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct)
    {
        await service.CloseAsync(id, ct);
        return NoContent();
    }
}
