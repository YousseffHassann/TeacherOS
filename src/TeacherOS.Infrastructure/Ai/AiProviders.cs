using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;

namespace TeacherOS.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>"Auto" (Anthropic when a key is configured, else Stub), "Anthropic", or "Stub".</summary>
    public string Provider { get; set; } = "Auto";
    /// <summary>Prefer the ANTHROPIC_API_KEY environment variable over putting the key here.</summary>
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "claude-opus-4-8";

    public string? ResolveApiKey() =>
        !string.IsNullOrWhiteSpace(ApiKey) ? ApiKey : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
}

/// <summary>Claude via the official Anthropic SDK. Adaptive thinking, text-only extraction.</summary>
public sealed class AnthropicCompletionProvider : IAiCompletionProvider
{
    private readonly AnthropicClient _client;
    private readonly AiOptions _options;

    public AnthropicCompletionProvider(IOptions<AiOptions> options)
    {
        _options = options.Value;
        _client = new AnthropicClient { ApiKey = _options.ResolveApiKey() };
    }

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        var response = await _client.Messages.Create(new MessageCreateParams
        {
            Model = _options.Model,
            MaxTokens = prompt.MaxTokens,
            Thinking = new ThinkingConfigAdaptive(),
            System = new List<TextBlockParam> { new() { Text = prompt.System } },
            Messages = [new() { Role = Role.User, Content = prompt.User }],
        }, cancellationToken: ct);

        var text = string.Concat(response.Content
            .Select(block => block.Value)
            .OfType<TextBlock>()
            .Select(block => block.Text));

        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException(
                $"The model returned no text (stop reason: {response.StopReason}).");

        return new AiCompletion(text, response.Model?.ToString() ?? _options.Model);
    }
}

/// <summary>
/// Deterministic offline provider used when no API key is configured (dev, demos, CI).
/// Output shapes match what the real provider is instructed to produce, so the whole
/// pipeline — parsing, history, UI editing — works without network access.
/// </summary>
public sealed class StubCompletionProvider : IAiCompletionProvider
{
    public const string ModelName = "stub-offline";

    public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        var text = prompt.Kind switch
        {
            AiPromptKind.ExamJson => """
                {"questions":[
                {"questionType":"Mcq","questionText":"[SAMPLE — configure an Anthropic API key for real generation] Which statement best describes the topic?","points":2,"correctAnswer":null,"explanation":"Option A is the definition.","options":[{"optionText":"The correct definition","isCorrect":true},{"optionText":"A common misconception","isCorrect":false},{"optionText":"An unrelated concept","isCorrect":false},{"optionText":"A partial answer","isCorrect":false}]},
                {"questionType":"TrueFalse","questionText":"The key principle of this topic always applies.","points":1,"correctAnswer":"false","explanation":"There are exceptions.","options":[]},
                {"questionType":"ShortAnswer","questionText":"Name the unit used to measure the main quantity in this topic.","points":2,"correctAnswer":"Sample answer","explanation":null,"options":[]}
                ]}
                """,
            AiPromptKind.HomeworkText => """
                1. Review the lesson notes and write a one-paragraph summary of the topic.
                2. Solve the five practice problems at the end of the chapter.
                3. Explain the main concept to a family member and note their questions.

                [SAMPLE OUTPUT — configure an Anthropic API key (Ai:ApiKey or ANTHROPIC_API_KEY) for real generation.]
                """,
            AiPromptKind.SummaryText => """
                ## Summary
                This is a sample summary of the pasted lesson text.

                ## Key points
                - First key point of the lesson
                - Second key point of the lesson

                ## Revision questions
                1. What is the main idea of this lesson?
                2. How does the concept apply in practice?
                3. What are the common mistakes to avoid?

                [SAMPLE OUTPUT — configure an Anthropic API key for real generation.]
                """,
            AiPromptKind.ParentMessageText => """
                Dear parent, I wanted to share a quick update about your child's recent progress in class. Please see the details we discussed and feel free to reach out with any questions. Thank you for your continued support.

                [Teacher name]

                [SAMPLE OUTPUT — configure an Anthropic API key for real generation.]
                """,
            _ => """
                Strengths: consistent attendance and steady homework submission.
                Risks: recent grades show a dip on the latest assessment.
                Recommended actions: review the last exam's weak topics; send a short practice set; follow up with the parent.

                [SAMPLE OUTPUT — configure an Anthropic API key for real generation.]
                """
        };

        return Task.FromResult(new AiCompletion(text.Trim(), ModelName));
    }
}
