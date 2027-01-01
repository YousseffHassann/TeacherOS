using System.Text.Json;
using System.Text.Json.Serialization;
using TeacherOS.Application.Ai;

namespace TeacherOS.Application.QuestionBank;

public interface IQuestionClassificationService
{
    /// <summary>Refines the pedagogy metadata (difficulty, Bloom level, estimated time, topic,
    /// keywords) of already-extracted questions. Best-effort: on any failure it returns the
    /// questions unchanged so it can never break the ingestion pipeline.</summary>
    Task<IReadOnlyList<ExtractedQuestionDto>> ClassifyAsync(
        IReadOnlyList<ExtractedQuestionDto> questions, string? context, CancellationToken ct = default);
}

/// <summary>
/// The "ClassificationAgent": batched calls that reconsider each extracted question's
/// difficulty, Bloom level, estimated time, topic, and keywords, then merges the refinements
/// back onto the questions (leaving text, type, choices, and answer untouched).
/// </summary>
public sealed class QuestionClassificationService(IAiCompletionProvider completionProvider)
    : IQuestionClassificationService
{
    private const int MaxTokens = 4000;
    private const int MaxQuestionChars = 600;

    // Around 40 questions the reply outgrows MaxTokens and is cut mid-JSON, which would silently
    // discard the metadata of the whole document.
    private const int BatchSize = 25;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private const string SystemPrompt = """
        You are a curriculum classifier. For each question you receive (identified by index),
        return refined teaching metadata as STRICT JSON only — no markdown, prose, or comments.
        Return exactly:
        {"classifications":[{"index":0,"difficulty":"Easy|Medium|Hard","bloomLevel":"Remember|Understand|Apply|Analyze|Evaluate|Create","estimatedTime":<seconds>,"topic":"short topic name","keywords":["keyword","..."]}]}
        Echo each question's index. Judge difficulty and Bloom level from the cognitive demand of
        the question, not its length. Keep the topic short (a few words) and keywords concise.
        """;

    public async Task<IReadOnlyList<ExtractedQuestionDto>> ClassifyAsync(
        IReadOnlyList<ExtractedQuestionDto> questions, string? context, CancellationToken ct = default)
    {
        // Offline completions are canned samples about another subject entirely.
        if (questions.Count == 0 || completionProvider.IsOffline) return questions;

        var classified = new List<ExtractedQuestionDto>(questions.Count);
        foreach (var batch in questions.Chunk(BatchSize))
            classified.AddRange(await ClassifyBatchAsync(batch, context, ct));
        return classified;
    }

    private async Task<IReadOnlyList<ExtractedQuestionDto>> ClassifyBatchAsync(
        IReadOnlyList<ExtractedQuestionDto> questions, string? context, CancellationToken ct)
    {
        Classification[] classifications;
        try
        {
            var payload = new
            {
                context = string.IsNullOrWhiteSpace(context) ? null : context,
                questions = questions.Select((q, i) => new
                {
                    index = i,
                    type = q.QuestionType.ToString(),
                    question = q.QuestionText.Length > MaxQuestionChars ? q.QuestionText[..MaxQuestionChars] : q.QuestionText,
                }),
            };
            var prompt = new AiPrompt(AiPromptKind.QuestionClassificationJson, SystemPrompt,
                JsonSerializer.Serialize(payload, Json), MaxTokens);
            var completion = await completionProvider.CompleteAsync(prompt, ct);
            classifications = Parse(completion.Text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Refinement only — keep the extraction's own metadata if classification fails.
            return questions;
        }

        var byIndex = classifications
            .Where(c => c.Index >= 0 && c.Index < questions.Count)
            .GroupBy(c => c.Index)
            .ToDictionary(g => g.Key, g => g.First());

        return questions.Select((q, i) => byIndex.TryGetValue(i, out var c) ? Merge(q, c) : q).ToList();
    }

    /// <summary>Applies a classification onto an extracted question, keeping the extraction's
    /// value wherever the classifier gave nothing usable. Public for tests.</summary>
    internal static ExtractedQuestionDto Merge(ExtractedQuestionDto question, Classification c)
    {
        var tags = question.Tags
            .Concat((c.Keywords ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()))
            .GroupBy(t => t.ToLowerInvariant())
            .Select(g => g.First())
            .ToList();

        return question with
        {
            Difficulty = QuestionExtractionService.MapDifficultyOrNull(c.Difficulty) ?? question.Difficulty,
            BloomLevel = QuestionExtractionService.MapBloom(c.BloomLevel) ?? question.BloomLevel,
            EstimatedTimeSeconds = c.EstimatedTime is > 0 ? c.EstimatedTime : question.EstimatedTimeSeconds,
            Topic = string.IsNullOrWhiteSpace(c.Topic) ? question.Topic : c.Topic.Trim(),
            Tags = tags,
        };
    }

    private static Classification[] Parse(string text)
    {
        var json = AiToolsService.StripFences(text);
        var envelope = JsonSerializer.Deserialize<ClassificationEnvelope>(json, Json);
        return envelope?.Classifications?.ToArray() ?? [];
    }

    private sealed class ClassificationEnvelope
    {
        [JsonPropertyName("classifications")] public List<Classification>? Classifications { get; set; }
    }

    internal sealed class Classification
    {
        [JsonPropertyName("index")] public int Index { get; set; }
        [JsonPropertyName("difficulty")] public string? Difficulty { get; set; }
        [JsonPropertyName("bloomLevel")] public string? BloomLevel { get; set; }
        [JsonPropertyName("estimatedTime")] public int? EstimatedTime { get; set; }
        [JsonPropertyName("topic")] public string? Topic { get; set; }
        [JsonPropertyName("keywords")] public List<string>? Keywords { get; set; }
    }
}
