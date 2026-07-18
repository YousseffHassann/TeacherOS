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
    QuestionClassificationJson = 7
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
