namespace TeacherOS.Application.Abstractions;

/// <summary>One live step of the assistant's agent loop, pushed while the POST is in flight.</summary>
public sealed record AssistantProgressUpdate(
    Guid ConversationId,
    /// <summary>"thinking" | "text_delta" | "tool_running" | "tool_done" | "tool_failed"</summary>
    string Kind,
    string? ToolName,
    /// <summary>Human summary of the step, localized to the requester's language. For
    /// "text_delta" it instead carries the raw reply fragment to append to the live bubble.</summary>
    string? Summary);

/// <summary>
/// Streams agent-loop progress to the requesting teacher's UI. Progress is an
/// enhancement: the POST response remains the source of truth, so implementations
/// must be fail-quiet. The API implements this over SignalR; the no-op default
/// keeps the application layer transport-agnostic (and tests silent).
/// </summary>
public interface IAssistantProgressNotifier
{
    Task NotifyAsync(Guid userId, AssistantProgressUpdate update, CancellationToken ct = default);
}

/// <summary>Default when no push transport is registered.</summary>
public sealed class NullAssistantProgressNotifier : IAssistantProgressNotifier
{
    public Task NotifyAsync(Guid userId, AssistantProgressUpdate update, CancellationToken ct = default) =>
        Task.CompletedTask;
}
