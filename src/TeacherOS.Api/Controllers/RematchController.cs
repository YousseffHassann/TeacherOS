using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Practice;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Rematch — short practice rounds on each student's weakest topics, answered one question at
/// a time with instant feedback. Students play their own rounds; staff read a student's history.
/// </summary>
[ApiController]
[Route("api/v1/rematch")]
[Authorize] // per-action roles below
public sealed class RematchController(IRematchService rematchService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    [HttpGet("me")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<MyRematchDto>> GetMine(CancellationToken ct) =>
        Ok(await rematchService.GetMineAsync(ct));

    /// <summary>Resumes the open round for the course, or builds a new one.</summary>
    [HttpPost("me/start")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<RematchSetDto>> Start(StartRematchRequest request, CancellationToken ct) =>
        Ok(await rematchService.StartAsync(request, ct));

    [HttpGet("{setId:guid}")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<RematchSetDto>> Get(Guid setId, CancellationToken ct) =>
        Ok(await rematchService.GetAsync(setId, ct));

    [HttpPost("{setId:guid}/answer")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<RematchSetDto>> Answer(Guid setId, AnswerRematchRequest request, CancellationToken ct) =>
        Ok(await rematchService.AnswerAsync(setId, request, ct));

    [HttpGet("students/{studentId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<IReadOnlyList<RematchHistoryItemDto>>> GetStudentHistory(
        Guid studentId, [FromQuery] Guid? courseId, CancellationToken ct) =>
        Ok(await rematchService.GetStudentHistoryAsync(studentId, courseId, ct));
}
