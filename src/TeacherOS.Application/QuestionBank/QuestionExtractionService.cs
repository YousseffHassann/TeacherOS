using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

public interface IQuestionExtractionService
{
    /// <summary>Extracts structured questions from already-parsed document text.</summary>
    Task<QuestionExtractionResult> ExtractFromTextAsync(string documentText, CancellationToken ct = default);
}

/// <summary>
/// Turns plain document text into structured questions by prompting the LLM for strict JSON.
/// This is the "QuestionExtractionAgent" of the pipeline; it owns only extraction — the
/// classification, embedding, and persistence stages are separate services.
/// </summary>
public sealed class QuestionExtractionService(IAiCompletionProvider completionProvider) : IQuestionExtractionService
{
    private const int MaxTokens = 4000;

    // A whole exam can hold dozens of questions whose JSON far exceeds any single model
    // response (and free tiers cap output hard, truncating into invalid JSON). So the
    // document is split into modest chunks that each yield a parseable batch, then merged.
    private const int MaxChunkChars = 1200;

    // Hard ceiling on chunks (≈ one LLM call each) per document. Without it a very large
    // upload fans out into hundreds of calls that can drain an entire daily token budget in
    // one operation — starving every other AI feature. At MaxChunkChars this covers roughly
    // 72k characters of text; anything larger is rejected up front (no tokens spent) so the
    // teacher splits the file rather than silently losing the tail.
    private const int MaxChunksPerDocument = 60;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string SystemPrompt = """
        You extract exam and assignment questions from raw document text and return them as
        STRICT JSON only. Never return markdown, code fences, comments, or any prose outside
        the JSON. If the text contains no questions, return {"questions":[]}.

        Return this exact shape:
        {"questions":[{
          "question": "the full question text",
          "questionType": "MCQ | TrueFalse | FillBlank | ShortAnswer | Essay | Matching | Ordering | Programming | Mathematical",
          "difficulty": "Easy | Medium | Hard",
          "marks": number,
          "correctAnswer": "for TrueFalse use 'true'/'false'; for FillBlank/ShortAnswer the expected answer; otherwise null",
          "explanation": "short rationale or null",
          "estimatedTime": integer seconds or null,
          "bloomLevel": "Remember | Understand | Apply | Analyze | Evaluate | Create or null",
          "subject": "best guess or null",
          "lesson": "best guess or null",
          "topic": "best guess or null",
          "tags": ["short", "keywords"],
          "choices": [{"text": "option text", "isCorrect": true|false}],
          "imageMarkers": [figure marker numbers belonging to this question, e.g. 1]
        }]}

        Rules: choices is [] for non-choice questions. For MCQ, mark exactly the correct option(s)
        isCorrect=true and include all options. Preserve the original wording of each question.
        The document text may contain figure markers like [IMAGE:1] — each marks where a
        figure/diagram appeared in the source. When a figure belongs to a question, list its
        number(s) in that question's "imageMarkers" array; do NOT copy the marker text into the
        question or choice text. Use "imageMarkers": [] for questions with no figure.
        """;

    public async Task<QuestionExtractionResult> ExtractFromTextAsync(string documentText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(documentText))
            throw new ConflictException(ValidationMessages.L(
                "The document had no readable text to extract questions from.",
                "لا يوجد نص قابل للقراءة في المستند لاستخراج الأسئلة منه."));

        var chunks = ChunkText(documentText, MaxChunkChars);
        if (chunks.Count > MaxChunksPerDocument)
            throw new ConflictException(ValidationMessages.L(
                $"This document is too large to process in one go (about {chunks.Count} sections). Please split it into smaller files and upload them separately.",
                $"هذا المستند كبير جدًا لمعالجته دفعة واحدة (حوالي {chunks.Count} قسم). يُرجى تقسيمه إلى ملفات أصغر ورفعها بشكل منفصل."));

        var all = new List<ExtractedQuestionDto>();
        string? modelName = null;
        var failures = 0;
        foreach (var chunk in chunks)
        {
            var prompt = new AiPrompt(AiPromptKind.QuestionExtractionJson, SystemPrompt, chunk, MaxTokens);
            try
            {
                var completion = await completionProvider.CompleteAsync(prompt, ct);
                modelName ??= completion.ModelName;
                all.AddRange(ParseExtractionJson(completion.Text));
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not AiQuotaExceededException)
            {
                // One unparseable/failed chunk must not lose the rest of a large document.
                // A quota exception is deliberately NOT caught here: the daily budget is spent,
                // so every remaining chunk would fail too — let it propagate and stop the loop.
                failures++;
            }
        }

        // Every chunk failed and nothing came back — surface the error rather than an
        // empty bank; a partial success (some chunks parsed) is kept and returned.
        if (all.Count == 0 && failures > 0)
            throw new ConflictException(ValidationMessages.L(
                "The AI response was not valid question JSON. Try again.",
                "استجابة الذكاء الاصطناعي لم تكن بصيغة أسئلة صالحة. حاول مرة أخرى."));

        return new QuestionExtractionResult(all, modelName ?? "unknown");
    }

    /// <summary>Splits text into chunks no larger than <paramref name="maxChars"/>, breaking
    /// only at line boundaries so a question is rarely severed. Blank-line runs (which usually
    /// separate items) are preferred split points.</summary>
    public static IReadOnlyList<string> ChunkText(string text, int maxChars)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (normalized.Length <= maxChars) return [normalized];

        var chunks = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var line in normalized.Split('\n'))
        {
            // A single monster line longer than the budget is emitted on its own.
            if (line.Length > maxChars)
            {
                if (current.Length > 0) { chunks.Add(current.ToString().Trim()); current.Clear(); }
                chunks.Add(line.Trim());
                continue;
            }
            if (current.Length + line.Length + 1 > maxChars && current.Length > 0)
            {
                chunks.Add(current.ToString().Trim());
                current.Clear();
            }
            current.Append(line).Append('\n');
        }
        if (current.Length > 0) chunks.Add(current.ToString().Trim());
        return chunks.Where(c => c.Length > 0).ToList();
    }

    /// <summary>Parses the model's JSON envelope into extracted questions. Public for tests.</summary>
    public static IReadOnlyList<ExtractedQuestionDto> ParseExtractionJson(string text)
    {
        var json = AiToolsService.StripFences(text);
        ExtractionEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<ExtractionEnvelope>(json, Json);
        }
        catch (JsonException)
        {
            throw new ConflictException(ValidationMessages.L(
                "The AI response was not valid question JSON. Try again.",
                "استجابة الذكاء الاصطناعي لم تكن بصيغة أسئلة صالحة. حاول مرة أخرى."));
        }

        return (envelope?.Questions ?? [])
            .Where(q => !string.IsNullOrWhiteSpace(q.Question))
            .Select(q => new ExtractedQuestionDto(
                StripImageMarkers(q.Question!),
                MapType(q.QuestionType),
                MapDifficulty(q.Difficulty),
                q.Marks is > 0 ? q.Marks.Value : 1,
                string.IsNullOrWhiteSpace(q.CorrectAnswer) ? null : q.CorrectAnswer.Trim(),
                string.IsNullOrWhiteSpace(q.Explanation) ? null : q.Explanation.Trim(),
                q.EstimatedTime is > 0 ? q.EstimatedTime : null,
                MapBloom(q.BloomLevel),
                Clean(q.Subject),
                Clean(q.Lesson),
                Clean(q.Topic),
                (q.Tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct().ToList(),
                (q.Choices ?? [])
                    .Select(c => new ExtractedChoiceDto(StripImageMarkers(c.Text ?? string.Empty), c.IsCorrect))
                    .Where(c => c.Text.Length > 0)
                    .ToList(),
                (q.ImageMarkers ?? []).Distinct().ToList()))
            .Where(dto => dto.QuestionText.Length > 0)
            .ToList();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static readonly Regex ImageMarkerPattern = new(@"\[IMAGE:\d+\]", RegexOptions.Compiled);
    private static readonly Regex DoubledSpaces = new(@" {2,}", RegexOptions.Compiled);

    /// <summary>The model is told to reference figures via "imageMarkers", never inline — but a
    /// marker it still echoes into question/choice text is stripped here so no [IMAGE:n]
    /// artifact ever reaches teachers or students.</summary>
    internal static string StripImageMarkers(string text) =>
        DoubledSpaces.Replace(ImageMarkerPattern.Replace(text, " "), " ").Trim();

    internal static BankQuestionType MapType(string? raw) => Normalize(raw) switch
    {
        "mcq" or "multiplechoice" or "choice" or "singlechoice" or "multichoice" => BankQuestionType.Mcq,
        "truefalse" or "tf" or "boolean" or "yesno" => BankQuestionType.TrueFalse,
        "fillblank" or "fillintheblank" or "fillinblank" or "cloze" or "blank" => BankQuestionType.FillBlank,
        "shortanswer" or "short" or "brief" => BankQuestionType.ShortAnswer,
        "essay" or "long" or "openended" or "written" => BankQuestionType.Essay,
        "matching" or "match" => BankQuestionType.Matching,
        "ordering" or "order" or "sequence" or "sequencing" => BankQuestionType.Ordering,
        "programming" or "coding" or "code" => BankQuestionType.Programming,
        "mathematical" or "math" or "maths" or "calculation" or "numeric" => BankQuestionType.Mathematical,
        _ => BankQuestionType.ShortAnswer
    };

    internal static QuestionDifficulty MapDifficulty(string? raw) =>
        MapDifficultyOrNull(raw) ?? QuestionDifficulty.Medium;

    /// <summary>Maps a difficulty label, or null when unrecognized — so a refinement stage
    /// can tell "the model said Medium" from "the model said nothing usable".</summary>
    internal static QuestionDifficulty? MapDifficultyOrNull(string? raw) => Normalize(raw) switch
    {
        "easy" or "beginner" or "basic" or "low" => QuestionDifficulty.Easy,
        "medium" or "moderate" or "intermediate" or "normal" => QuestionDifficulty.Medium,
        "hard" or "difficult" or "advanced" or "high" => QuestionDifficulty.Hard,
        _ => null
    };

    internal static BloomLevel? MapBloom(string? raw) => Normalize(raw) switch
    {
        "remember" or "knowledge" or "recall" => BloomLevel.Remember,
        "understand" or "comprehension" or "comprehend" => BloomLevel.Understand,
        "apply" or "application" => BloomLevel.Apply,
        "analyze" or "analyse" or "analysis" => BloomLevel.Analyze,
        "evaluate" or "evaluation" or "evaluating" => BloomLevel.Evaluate,
        "create" or "synthesis" or "creating" => BloomLevel.Create,
        _ => null
    };

    private static string Normalize(string? raw) =>
        new string((raw ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private sealed class ExtractionEnvelope
    {
        [JsonPropertyName("questions")] public List<ExtractionItem>? Questions { get; set; }
    }

    private sealed class ExtractionItem
    {
        [JsonPropertyName("question")] public string? Question { get; set; }
        [JsonPropertyName("questionType")] public string? QuestionType { get; set; }
        [JsonPropertyName("difficulty")] public string? Difficulty { get; set; }
        [JsonPropertyName("marks")] public decimal? Marks { get; set; }
        [JsonPropertyName("correctAnswer")] public string? CorrectAnswer { get; set; }
        [JsonPropertyName("explanation")] public string? Explanation { get; set; }
        [JsonPropertyName("estimatedTime")] public int? EstimatedTime { get; set; }
        [JsonPropertyName("bloomLevel")] public string? BloomLevel { get; set; }
        [JsonPropertyName("subject")] public string? Subject { get; set; }
        [JsonPropertyName("lesson")] public string? Lesson { get; set; }
        [JsonPropertyName("topic")] public string? Topic { get; set; }
        [JsonPropertyName("tags")] public List<string>? Tags { get; set; }
        [JsonPropertyName("choices")] public List<ExtractionChoice>? Choices { get; set; }
        [JsonPropertyName("imageMarkers")] public List<int>? ImageMarkers { get; set; }
    }

    private sealed class ExtractionChoice
    {
        [JsonPropertyName("text")] public string? Text { get; set; }
        [JsonPropertyName("isCorrect")] public bool IsCorrect { get; set; }
    }
}
