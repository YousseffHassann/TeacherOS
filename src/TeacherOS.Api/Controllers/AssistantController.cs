using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Ai.Assistant;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/assistant")]
// Deliberately NOT PlatformAdmin: that role bypasses tenant scoping, so an assistant
// session would read (and write!) across every tenant on the platform.
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
[EnableRateLimiting("ai")]
public sealed class AssistantController(IAssistantService assistant) : ControllerBase
{
    [HttpGet("conversations")]
    [DisableRateLimiting]
    public async Task<ActionResult<PagedResult<ConversationSummaryDto>>> GetConversations(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await assistant.GetConversationsAsync(page, pageSize, ct));

    [HttpGet("conversations/{conversationId:guid}")]
    [DisableRateLimiting]
    public async Task<ActionResult<AssistantThreadDto>> GetThread(Guid conversationId, CancellationToken ct) =>
        Ok(await assistant.GetThreadAsync(conversationId, ct));

    [HttpPost("messages")]
    public async Task<ActionResult<AssistantThreadDto>> Send(
        SendAssistantMessageRequest request, CancellationToken ct) =>
        Ok(await assistant.SendAsync(request, ct));

    [HttpPost("pending")]
    public async Task<ActionResult<AssistantThreadDto>> ResolvePending(
        ResolvePendingRequest request, CancellationToken ct) =>
        Ok(await assistant.ResolvePendingAsync(request, ct));

    [HttpDelete("conversations/{conversationId:guid}")]
    [DisableRateLimiting]
    public async Task<IActionResult> DeleteConversation(Guid conversationId, CancellationToken ct)
    {
        await assistant.DeleteConversationAsync(conversationId, ct);
        return NoContent();
    }
}
