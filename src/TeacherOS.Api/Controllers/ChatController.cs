using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Messaging;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/chat")]
[Authorize] // staff and portal users; the service scopes every call to the caller's side
public sealed class ChatController(IChatService chatService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    /// <summary>The center's shared inbox (staff).</summary>
    [HttpGet("conversations")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<PagedResult<ConversationListItemDto>>> GetConversations(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await chatService.GetConversationsAsync(page, pageSize, ct));

    /// <summary>Opens (or returns) the thread with a student or parent (staff).</summary>
    [HttpPost("conversations")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ConversationDto>> StartConversation(StartConversationRequest request, CancellationToken ct) =>
        Ok(await chatService.StartConversationAsync(request, ct));

    /// <summary>The signed-in student's/parent's own thread with the center.</summary>
    [HttpGet("my-conversation")]
    [Authorize(Roles = $"{RoleNames.Student},{RoleNames.Parent}")]
    public async Task<ActionResult<ConversationDto>> GetMyConversation(CancellationToken ct) =>
        Ok(await chatService.GetMyConversationAsync(ct));

    [HttpGet("conversations/{conversationId:guid}/messages")]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        // DateTimeOffset: the query binder would shift a Z-suffixed DateTime to server-local time.
        Guid conversationId, [FromQuery] DateTimeOffset? beforeUtc = null, [FromQuery] int take = 50,
        CancellationToken ct = default) =>
        Ok(await chatService.GetMessagesAsync(conversationId, beforeUtc?.UtcDateTime, take, ct));

    [HttpPost("conversations/{conversationId:guid}/messages")]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        Guid conversationId, SendMessageRequest request, CancellationToken ct) =>
        Ok(await chatService.SendMessageAsync(conversationId, request, ct));

    [HttpPost("conversations/{conversationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid conversationId, CancellationToken ct)
    {
        await chatService.MarkReadAsync(conversationId, ct);
        return NoContent();
    }

    /// <summary>Unread total for the caller's side — drives the nav badge.</summary>
    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> GetUnreadCount(CancellationToken ct) =>
        Ok(await chatService.GetUnreadCountAsync(ct));
}
