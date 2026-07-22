using Microsoft.AspNetCore.SignalR;
using TeacherOS.Api.Hubs;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Messaging;

namespace TeacherOS.Api.Infrastructure;

/// <summary>SignalR implementation of the chat push seam. Fail-quiet by design: a broken
/// push must never fail the send — the POST response is the source of truth.</summary>
public sealed class SignalRChatRealtimeNotifier(
    IHubContext<ChatHub> hub,
    ILogger<SignalRChatRealtimeNotifier> logger) : IChatRealtimeNotifier
{
    public async Task MessageSentAsync(Guid tenantId, Guid participantUserId, ChatMessageDto message, CancellationToken ct = default)
    {
        try
        {
            // Both sides get the event (including the sender's other tabs/devices);
            // clients filter by conversationId.
            await hub.Clients
                .Groups(ChatHub.StaffGroup(tenantId), ChatHub.UserGroup(participantUserId))
                .SendAsync(ChatHub.MessageEvent, message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Chat message push failed (conversation {ConversationId})",
                message.ConversationId);
        }
    }
}
