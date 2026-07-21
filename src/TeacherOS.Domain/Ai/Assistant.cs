using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Ai;

/// <summary>A teacher's chat thread with the AI assistant. Deleting a conversation is a
/// HARD delete (messages and tool executions carry PII inside their JSON).</summary>
public class AiConversation : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Short title derived from the first user message.</summary>
    public required string Title { get; set; }
    public DateTime LastMessageAtUtc { get; set; }
    public ICollection<AiMessage> Messages { get; set; } = [];
}

public enum AiMessageRole
{
    User = 1,
    Assistant = 2,
    /// <summary>Tool results fed back to the model (persisted for a faithful replay of the loop).</summary>
    Tool = 3,
}

/// <summary>One turn in a conversation. Tool calls/results ride as JSON side-channels.</summary>
public class AiMessage : BaseEntity
{
    public Guid ConversationId { get; set; }
    /// <summary>Monotonic order within the conversation, assigned by AssistantService.
    /// Timestamps are NOT unique enough: the agent loop appends several messages within
    /// the same millisecond, and turn order must be exact or tool_use/tool_result
    /// pairing breaks at the provider.</summary>
    public long Sequence { get; set; }
    public AiMessageRole Role { get; set; }
    /// <summary>Visible text (may be empty for pure tool-call turns).</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>Assistant turns: the model's tool calls, serialized as JSON array.</summary>
    public string? ToolCallsJson { get; set; }
    /// <summary>Tool turns: the executed results, serialized as JSON array.</summary>
    public string? ToolResultsJson { get; set; }
    public string? ModelName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public AiConversation? Conversation { get; set; }
}

public enum AiToolExecutionStatus
{
    /// <summary>Consequential tool call waiting for the teacher's explicit approval.</summary>
    PendingConfirmation = 1,
    Succeeded = 2,
    Failed = 3,
    /// <summary>Teacher declined the pending action.</summary>
    Rejected = 4,
    /// <summary>Claimed by an approval request (concurrency guard against double execution).</summary>
    Executing = 5,
}

/// <summary>Audit row for every tool call the assistant makes (executed or not).</summary>
public class AiToolExecution : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid RequestedByUserId { get; set; }
    /// <summary>The provider's id for this call within the assistant turn.</summary>
    public required string ToolCallId { get; set; }
    public required string ToolName { get; set; }
    public required string ArgumentsJson { get; set; }
    public string? ResultJson { get; set; }
    public AiToolExecutionStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public int? DurationMs { get; set; }
}
