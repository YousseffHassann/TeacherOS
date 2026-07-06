using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// AI tools for teachers. All output is a draft the teacher edits before using —
/// nothing is auto-published or auto-sent. Rate-limited per user (spec §16).
/// </summary>
[ApiController]
[Route("api/v1/ai")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
[EnableRateLimiting("ai")]
public sealed class AiController(IAiToolsService aiTools) : ControllerBase
{
    [HttpPost("generate-exam")]
    public async Task<ActionResult<GeneratedExamDto>> GenerateExam(GenerateExamRequest request, CancellationToken ct) =>
        Ok(await aiTools.GenerateExamAsync(request, ct));

    [HttpPost("generate-homework")]
    public async Task<ActionResult<GeneratedTextDto>> GenerateHomework(GenerateHomeworkRequest request, CancellationToken ct) =>
        Ok(await aiTools.GenerateHomeworkAsync(request, ct));

    [HttpPost("generate-summary")]
    public async Task<ActionResult<GeneratedTextDto>> GenerateSummary(GenerateSummaryRequest request, CancellationToken ct) =>
        Ok(await aiTools.GenerateSummaryAsync(request, ct));

    [HttpPost("generate-parent-message")]
    public async Task<ActionResult<GeneratedTextDto>> GenerateParentMessage(GenerateParentMessageRequest request, CancellationToken ct) =>
        Ok(await aiTools.GenerateParentMessageAsync(request, ct));

    [HttpPost("generate-student-insight")]
    public async Task<ActionResult<GeneratedTextDto>> GenerateInsight(GenerateInsightRequest request, CancellationToken ct) =>
        Ok(await aiTools.GenerateInsightAsync(request, ct));

    [HttpGet("history")]
    [DisableRateLimiting] // reads are cheap; only generations are limited
    public async Task<ActionResult<PagedResult<AiHistoryItemDto>>> GetHistory(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await aiTools.GetHistoryAsync(page, pageSize, ct));
}
