using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Ai;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// The teacher copilot: a chat endpoint backed by an agent that looks up real student data
/// (via tenant-scoped tools) before answering. Read-only — it never mutates data or sends
/// anything on the teacher's behalf. Rate-limited per user like the other AI tools.
/// </summary>
[ApiController]
[Route("api/v1/assistant")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
[EnableRateLimiting("ai")]
public sealed class AssistantController(IAssistantAgent assistant) : ControllerBase
{
    [HttpPost("chat")]
    public async Task<ActionResult<AssistantReplyDto>> Chat(AssistantAskRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(new { message = "Message is required." });

        if (!assistant.IsAvailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "The assistant requires an Anthropic API key (Ai:ApiKey or ANTHROPIC_API_KEY)." });

        return Ok(await assistant.AskAsync(request.Message.Trim(), ct));
    }
}
