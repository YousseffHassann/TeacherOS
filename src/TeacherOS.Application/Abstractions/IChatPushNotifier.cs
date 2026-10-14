using TeacherOS.Application.Messaging;

namespace TeacherOS.Application.Abstractions;

/// <summary>
/// The system-notification leg of a chat message: an alert on every device of the people on
/// the other side of the thread, so it reaches them with the app closed — which the realtime
/// leg cannot. Fire-and-forget and fail-quiet like that leg; the no-op default keeps tests
/// and servers without push silent.
/// </summary>
public interface IChatPushNotifier
{
    Task MessageSentAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientUserIds, ChatMessageDto message, CancellationToken ct = default);
}

/// <summary>Default when no push channel is registered.</summary>
public sealed class NullChatPushNotifier : IChatPushNotifier
{
    public Task MessageSentAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientUserIds, ChatMessageDto message, CancellationToken ct = default) =>
        Task.CompletedTask;
}
