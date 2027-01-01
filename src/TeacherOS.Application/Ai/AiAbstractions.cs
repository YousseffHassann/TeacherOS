namespace TeacherOS.Application.Ai;

/// <summary>Tells providers (and the offline stub) what shape of output is expected.</summary>
public enum AiPromptKind
{
    ExamJson = 1,
    HomeworkText = 2,
    SummaryText = 3,
    ParentMessageText = 4,
    InsightText = 5,
    QuestionExtractionJson = 6,
    QuestionClassificationJson = 7,
    /// <summary>Student Q&A grounded in course materials (RAG).</summary>
    KnowledgeAnswerText = 8,
    /// <summary>Fills in the missing script of a student name during roster import
    /// (Arabic → Latin or Latin → Arabic), one batched call per import.</summary>
    NameTransliterationJson = 9,
    /// <summary>Scores students' essay answers against the teacher's model answer, one
    /// batched call per exam attempt (see EssayGradingService).</summary>
    EssayGradingJson = 10
}

public sealed record AiPrompt(
    AiPromptKind Kind,
    string System,
    string User,
    int MaxTokens = 8000);

public sealed record AiCompletion(string Text, string ModelName);

/// <summary>
/// The single seam to the LLM vendor. Swapping Anthropic for another provider (or the
/// offline stub used in dev/tests) is a DI registration, not a code change.
/// </summary>
public interface IAiCompletionProvider
{
    Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default);

    /// <summary>True when no AI is configured and completions are canned samples. Callers whose
    /// output is stored as real content (the question bank) must not use those samples.</summary>
    bool IsOffline => false;
}

/// <summary>DI keys for provider variants resolved via keyed services.</summary>
public static class AiProviderKeys
{
    /// <summary>Completion provider for question-bank document extraction — a heavy,
    /// large-output task that can run on a different vendor (e.g. Gemini's bigger free
    /// limits) than the quick AI tools. Falls back to the shared provider when the
    /// dedicated QuestionBankAi section is not configured.</summary>
    public const string QuestionBank = "questionbank";
}

/* ---------------------------------------------------------------------------
 * Multi-turn chat with tool calling — the assistant's seam. Kept separate from
 * IAiCompletionProvider so the existing one-shot tools stay untouched.
 * ------------------------------------------------------------------------- */

public enum AiChatRole
{
    User = 1,
    Assistant = 2,
    /// <summary>Carries tool results back to the model.</summary>
    Tool = 3,
}

/// <summary>A tool the model may call. Parameters are a JSON Schema object string.</summary>
public sealed record AiToolDefinition(string Name, string Description, string ParametersJsonSchema);

/// <summary>One tool invocation requested by the model.</summary>
public sealed record AiToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>The outcome of one tool invocation, addressed back to its call id.</summary>
public sealed record AiToolResult(string ToolCallId, string ContentJson, bool IsError = false);

/// <summary>
/// One turn. User turns carry Text; Assistant turns carry Text and/or ToolCalls;
/// Tool turns carry ToolResults.
/// </summary>
public sealed record AiChatTurn(
    AiChatRole Role,
    string? Text = null,
    IReadOnlyList<AiToolCall>? ToolCalls = null,
    IReadOnlyList<AiToolResult>? ToolResults = null);

public sealed record AiChatRequest(
    string System,
    IReadOnlyList<AiChatTurn> Turns,
    IReadOnlyList<AiToolDefinition> Tools,
    int MaxTokens = 4000);

/// <summary>ToolCalls non-empty means the caller must execute them and continue the loop.</summary>
public sealed record AiChatResponse(
    string? Text,
    IReadOnlyList<AiToolCall> ToolCalls,
    string ModelName);

public interface IAiChatProvider
{
    Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default);

    /// <summary>
    /// Same as <see cref="ChatAsync"/>, but invokes <paramref name="onTextDelta"/> with each text
    /// fragment as the model produces it, then returns the fully-assembled response (accumulated
    /// text + any tool calls) so the loop persists and continues exactly as in the non-streaming
    /// path. Tool-call fragments are accumulated silently — only human-visible text is streamed.
    /// </summary>
    Task<AiChatResponse> ChatStreamingAsync(
        AiChatRequest request,
        Func<string, CancellationToken, Task> onTextDelta,
        CancellationToken ct = default);
}
