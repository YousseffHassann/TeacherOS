using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>The family portal's view of a child's learning, from the mastery map.</summary>
[ApiController]
[Route("api/v1/mastery/children")]
[Authorize(Roles = RoleNames.Parent)]
public sealed class ChildProgressController(IChildProgressService childProgress) : ControllerBase
{
    /// <summary>Strong and weak topics, recent improvement, upcoming exam forecasts and practice.</summary>
    [HttpGet("{studentId:guid}")]
    public async Task<ActionResult<ChildProgressDto>> Get(Guid studentId, CancellationToken ct) =>
        Ok(await childProgress.GetAsync(studentId, ct));
}
