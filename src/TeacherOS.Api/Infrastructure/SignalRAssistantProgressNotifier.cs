using Microsoft.AspNetCore.SignalR;
using TeacherOS.Api.Hubs;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Api.Infrastructure;

/// <summary>SignalR implementation of the assistant progress seam. Fail-quiet by design:
/// a broken push must never fail the agent loop — the POST response is the source of truth.</summary>
public sealed class SignalRAssistantProgressNotifier(
    IHubContext<AssistantHub> hub,
    ILogger<SignalRAssistantProgressNotifier> logger) : IAssistantProgressNotifier
{
    public async Task NotifyAsync(Guid userId, AssistantProgressUpdate update, CancellationToken ct = default)
    {
        try
        {
            await hub.Clients
                .Group(AssistantHub.UserGroup(userId))
                .SendAsync(AssistantHub.EventName, update, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Assistant progress push failed (conversation {ConversationId})",
                update.ConversationId);
        }
    }
}
