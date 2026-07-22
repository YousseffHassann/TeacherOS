using TeacherOS.Application.Messaging;

namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Pushes a freshly persisted chat message to the tenant's shared staff inbox and to the
/// participant's devices. Push is an enhancement — the POST response and GET refresh remain
/// the source of truth, so implementations must be fail-quiet. The API implements this over
/// SignalR; the no-op default keeps the application layer transport-agnostic (and tests silent).
/// </summary>
public interface IChatRealtimeNotifier
{
    Task MessageSentAsync(Guid tenantId, Guid participantUserId, ChatMessageDto message, CancellationToken ct = default);
}

/// <summary>Default when no push transport is registered.</summary>
public sealed class NullChatRealtimeNotifier : IChatRealtimeNotifier
{
    public Task MessageSentAsync(Guid tenantId, Guid participantUserId, ChatMessageDto message, CancellationToken ct = default) =>
        Task.CompletedTask;
}
