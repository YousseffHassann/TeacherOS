using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>Shared classification of provider errors so daily-quota exhaustion is handled
/// the same way across the OpenAI/Groq and Gemini REST providers.</summary>
internal static class AiProviderErrors
{
    /// <summary>
    /// True when a 429 body signals a *daily* budget is spent (Groq's "tokens per day (TPD)",
    /// Gemini's "PerDay" quota), as opposed to a transient per-minute rate limit. Retrying a
    /// daily-limit error is futile (the reset is hours away) and only wastes further calls, so
    /// the caller should fail fast instead of spinning through its retry budget.
    /// </summary>
    public static bool IsDailyQuota(string body)
    {
        if (string.IsNullOrEmpty(body)) return false;
        var b = body.ToLowerInvariant();
        return b.Contains("per day")
            || b.Contains("perday")
            || b.Contains("per-day")
            || b.Contains("(tpd)")
            || b.Contains("(rpd)")
            || b.Contains("tokens per day")
            || b.Contains("requests per day");
    }
}

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>"Auto" (provider inferred from the key, Stub when none), "Anthropic", "OpenAI", "Gemini", or "Stub".
    /// "Offline" in the QuestionBankAi section makes extraction use the free built-in reader even when
    /// other features have an AI key.</summary>
    public string Provider { get; set; } = "Auto";

    /// <summary>Whether this section explicitly asks for no AI at all.</summary>
    public bool IsForcedOffline => Provider.Equals("Offline", StringComparison.OrdinalIgnoreCase);
    /// <summary>Prefer the ANTHROPIC_API_KEY / OPENAI_API_KEY / GEMINI_API_KEY env variables over putting the key here.</summary>
    public string? ApiKey { get; set; }
    /// <summary>Several keys for this same provider config. Each becomes its own failover
    /// candidate (a spent quota on one rolls over to the next), so adding a key is one line here
    /// instead of a duplicated entry under Fallbacks. When ApiKey is also set it is tried first.</summary>
    public List<string>? ApiKeys { get; set; }
    public string Model { get; set; } = "claude-opus-4-8";
    /// <summary>Optional OpenAI-compatible endpoint (Groq, OpenRouter, Mistral…).
    /// Null/empty = api.openai.com. Set Model to a name that host serves.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Embedding model for the question-bank semantic layer (OpenAI embeddings API).</summary>
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";

    /// <summary>Key for the embeddings API. Falls back to OPENAI_API_KEY, then to the main key
    /// if that one is an OpenAI-style key. When none resolves, the offline stub is used.</summary>
    public string? EmbeddingApiKey { get; set; }

    /// <summary>Ordered failover providers tried when the primary is down or its quota is spent.
    /// Each entry is a full provider config (Provider/ApiKey(s)/Model/BaseUrl/EmbeddingModel/…), so
    /// a chain can mix vendors freely (e.g. Gemini → Groq); for several keys of the SAME provider
    /// prefer one entry with ApiKeys over duplicated entries here. Nested Fallbacks on these
    /// entries are ignored — failover is a single level deep.</summary>
    public List<AiOptions>? Fallbacks { get; set; }

    public string? ResolveEmbeddingApiKey()
    {
        if (!string.IsNullOrWhiteSpace(EmbeddingApiKey)) return EmbeddingApiKey;
        var openAiEnv = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(openAiEnv)) return openAiEnv;
        // The main key is usable for embeddings only if it's an OpenAI-style key.
        var main = ResolveApiKey();
        return !string.IsNullOrWhiteSpace(main) && !KeyLooksAnthropic() && !KeyLooksGoogle() ? main : null;
    }

    public string? ResolveApiKey() =>
        !string.IsNullOrWhiteSpace(ApiKey) ? ApiKey
        : ApiKeys?.FirstOrDefault(k => !string.IsNullOrWhiteSpace(k))
            ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
            ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
            ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");

    /// <summary>
    /// This entry as concrete single-key candidates for the failover rotation: one copy per
    /// configured key (ApiKey first when set, then each ApiKeys entry; blanks and duplicates
    /// dropped). With at most one key it returns this instance unchanged, so env-var key
    /// resolution keeps working. Fallbacks are never carried onto the copies — expanding the
    /// chain is the caller's job.
    /// </summary>
    public IReadOnlyList<AiOptions> ExpandApiKeys()
    {
        var keys = new List<string>();
        if (!string.IsNullOrWhiteSpace(ApiKey)) keys.Add(ApiKey);
        foreach (var key in ApiKeys ?? [])
            if (!string.IsNullOrWhiteSpace(key) && !keys.Contains(key))
                keys.Add(key);

        if (keys.Count <= 1) return [this];
        return keys.Select(key => new AiOptions
        {
            Provider = Provider,
            ApiKey = key,
            Model = Model,
            BaseUrl = BaseUrl,
            EmbeddingModel = EmbeddingModel,
            EmbeddingApiKey = EmbeddingApiKey,
        }).ToList();
    }

    /// <summary>The concrete provider to use: the explicit setting, or inferred from the key
    /// ("anthropic"/"openai"/"gemini"), or "stub" when no key is configured for it.</summary>
    public string ResolveProvider() => Provider.ToLowerInvariant() switch
    {
        // A provider named without a key is not configured (the shipped QuestionBankAi section names
        // Gemini and leaves the key empty): calling it could only fail. A custom BaseUrl may be a
        // local server that needs no key.
        "anthropic" or "openai" or "gemini"
            when !string.IsNullOrWhiteSpace(ResolveApiKey()) || !string.IsNullOrWhiteSpace(BaseUrl) => Provider.ToLowerInvariant(),
        "anthropic" or "openai" or "gemini" or "stub" or "offline" => "stub",
        _ => string.IsNullOrWhiteSpace(ResolveApiKey()) ? "stub"
            : KeyLooksAnthropic() ? "anthropic"
            : KeyLooksGoogle() ? "gemini"
            : "openai"
    };

    /// <summary>Anthropic keys are "sk-ant-…"; any other key is treated as OpenAI.</summary>
    public bool KeyLooksAnthropic() =>
        ResolveApiKey()?.StartsWith("sk-ant-", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Google keys: "AIza…" (AI Studio) or "AQ.…" (Vertex express mode).</summary>
    public bool KeyLooksGoogle()
    {
        var key = ResolveApiKey();
        return key is not null
            && (key.StartsWith("AIza", StringComparison.Ordinal)
                || key.StartsWith("AQ.", StringComparison.Ordinal));
    }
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

/// <summary>GPT via the OpenAI chat-completions REST API (no SDK dependency).</summary>
public sealed class OpenAiCompletionProvider(IOptions<AiOptions> options) : IAiCompletionProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(options.Value.BaseUrl)
            ? "https://api.openai.com/v1"
            : options.Value.BaseUrl.TrimEnd('/');
        var isOpenAiItself = baseUrl.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);

        // Guard against a Claude/Gemini model name left in config when talking to OpenAI
        // itself; custom hosts (Groq, OpenRouter…) serve their own names — trust the config.
        var model = options.Value.Model;
        if (isOpenAiItself
            && (model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                || model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)))
            model = "gpt-4o-mini";

        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            // OpenAI's newest models require max_completion_tokens; most compatible
            // hosts still expect the classic max_tokens. Free tiers (Groq: 8k TPM,
            // where max_tokens counts against the budget) need the output capped.
            [isOpenAiItself ? "max_completion_tokens" : "max_tokens"] =
                isOpenAiItself ? prompt.MaxTokens : Math.Min(prompt.MaxTokens, 4000),
            ["messages"] = new object[]
            {
                new { role = "system", content = prompt.System },
                new { role = "user", content = prompt.User },
            },
        };

        // Free/compatible tiers (e.g. Groq's 8k tokens/minute) return 429 under load; a few
        // spaced retries — honoring Retry-After — let a transient rate limit clear instead of
        // failing the document. (A fresh request per attempt: HttpRequestMessage is single-use.)
        string body = "";
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
            request.Headers.Authorization = new("Bearer", options.Value.ResolveApiKey());
            request.Content = JsonContent.Create(payload);

            using var response = await Http.SendAsync(request, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) break;

            // A daily budget (Groq TPD) is spent: retrying won't clear before the reset, and
            // each attempt just fails again — surface a clean "try later" and stop immediately.
            if ((int)response.StatusCode == 429 && AiProviderErrors.IsDailyQuota(body))
                throw new AiQuotaExceededException();

            var retryable = (int)response.StatusCode is 429 or 500 or 503;
            if (!retryable || attempt == 3)
                throw new InvalidOperationException(
                    $"AI request to {baseUrl} failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");

            var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 3 * attempt;
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 30)), ct);
        }

        using var json = JsonDocument.Parse(body);
        var text = json.RootElement.GetProperty("choices")[0]
            .GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("The model returned no text.");

        var modelName = json.RootElement.TryGetProperty("model", out var m) ? m.GetString() : null;
        return new AiCompletion(text, modelName ?? model);
    }
}

/// <summary>Gemini via the Google AI Studio REST API (no SDK dependency).</summary>
public sealed class GeminiCompletionProvider(IOptions<AiOptions> options) : IAiCompletionProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        // Guard against a Claude/GPT model name left in config when the key is Google's.
        var model = options.Value.Model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                    || options.Value.Model.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)
            ? "gemini-flash-latest"
            : options.Value.Model;

        var url = "https://generativelanguage.googleapis.com/v1beta/models/" +
                  $"{model}:generateContent?key={options.Value.ResolveApiKey()}";

        // gemini-flash-latest is a "thinking" model whose hidden reasoning is billed against
        // maxOutputTokens. On a dense chunk that reasoning eats the budget and the JSON answer is
        // truncated (finishReason MAX_TOKENS) into an unparseable fragment — the cause of "the AI
        // response was not valid question JSON". For the structured tasks we pin the response to
        // JSON mode (constrained decoding → always complete, fence-free JSON) and raise the output
        // ceiling so thinking + the answer both fit. We can't simply switch thinking off: Gemini
        // 3.x rejects thinkingBudget with a 400, so we buy headroom instead of fighting the model.
        var jsonMode = prompt.Kind is AiPromptKind.ExamJson
            or AiPromptKind.QuestionExtractionJson
            or AiPromptKind.QuestionClassificationJson
            or AiPromptKind.NameTransliterationJson
            or AiPromptKind.EssayGradingJson;
        const int JsonHeadroomTokens = 8000;
        var generationConfig = new Dictionary<string, object>
        {
            ["maxOutputTokens"] = jsonMode ? Math.Max(prompt.MaxTokens, JsonHeadroomTokens) : prompt.MaxTokens,
        };
        if (jsonMode) generationConfig["responseMimeType"] = "application/json";

        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = prompt.System } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = prompt.User } } } },
            generationConfig,
        };

        // The free tier 429/503s under load; a couple of spaced retries usually land.
        string body = "";
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            using var response = await Http.PostAsJsonAsync(url, payload, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) break;

            // Daily quota spent (Gemini "PerDay"): fail fast rather than retry into the wall.
            if ((int)response.StatusCode == 429 && AiProviderErrors.IsDailyQuota(body))
                throw new AiQuotaExceededException();

            var retryable = (int)response.StatusCode is 429 or 500 or 503;
            if (!retryable || attempt == 3)
                throw new InvalidOperationException(
                    $"Gemini request failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");
            await Task.Delay(TimeSpan.FromSeconds(3 * attempt), ct);
        }

        using var json = JsonDocument.Parse(body);
        var parts = json.RootElement.GetProperty("candidates")[0]
            .GetProperty("content").GetProperty("parts");
        var text = string.Concat(parts.EnumerateArray()
            .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null));
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("The model returned no text.");

        var modelName = json.RootElement.TryGetProperty("modelVersion", out var v) ? v.GetString() : null;
        return new AiCompletion(text, modelName ?? model);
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

    public bool IsOffline => true;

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
            AiPromptKind.QuestionExtractionJson => """
                {"questions":[
                {"question":"[SAMPLE — configure an Anthropic API key for real extraction] What is polymorphism in object-oriented programming?","questionType":"MCQ","difficulty":"Medium","marks":2,"correctAnswer":null,"explanation":"Polymorphism lets one interface represent many forms.","estimatedTime":90,"bloomLevel":"Understand","subject":"Programming","lesson":"OOP","topic":"Polymorphism","tags":["OOP","C#"],"choices":[{"text":"The ability to take many forms","isCorrect":true},{"text":"Hiding internal state","isCorrect":false},{"text":"Reusing a base class","isCorrect":false},{"text":"Grouping related data","isCorrect":false}],"imageMarkers":[1]},
                {"question":"A subclass can override a virtual method of its base class.","questionType":"TrueFalse","difficulty":"Easy","marks":1,"correctAnswer":"true","explanation":null,"estimatedTime":30,"bloomLevel":"Remember","subject":"Programming","lesson":"OOP","topic":"Inheritance","tags":["OOP"],"choices":[],"imageMarkers":[]},
                {"question":"Define encapsulation in one sentence.","questionType":"ShortAnswer","difficulty":"Medium","marks":2,"correctAnswer":"Bundling data with the methods that operate on it and restricting direct access.","explanation":null,"estimatedTime":120,"bloomLevel":"Understand","subject":"Programming","lesson":"OOP","topic":"Encapsulation","tags":["OOP"],"choices":[],"imageMarkers":[]}
                ]}
                """,
            AiPromptKind.QuestionClassificationJson => """
                {"classifications":[
                {"index":0,"difficulty":"Hard","bloomLevel":"Analyze","estimatedTime":120,"topic":"Polymorphism","keywords":["inheritance","abstraction"]},
                {"index":1,"difficulty":"Easy","bloomLevel":"Remember","estimatedTime":30,"topic":"Inheritance","keywords":["virtual methods"]},
                {"index":2,"difficulty":"Medium","bloomLevel":"Understand","estimatedTime":90,"topic":"Encapsulation","keywords":["data hiding"]}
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
            // Offline: transliterate nothing. The import then falls back to its deterministic
            // Arabic→Latin table, and any row still missing a name is flagged for the teacher —
            // which is honest, where inventing sample names would corrupt a real roster.
            AiPromptKind.NameTransliterationJson => """{"names":[]}""",
            // Offline: grade nothing. Invented scores would land in real grade books, so the
            // essays simply stay pending for the teacher — the honest outcome without a model.
            AiPromptKind.EssayGradingJson => """{"grades":[]}""",
            AiPromptKind.KnowledgeAnswerText => """
                Based on the course materials, the key idea is explained in the uploaded notes: review the
                highlighted section for the definition and the worked example that follows it.

                [SAMPLE OUTPUT — configure an AI API key (Ai:ApiKey or an *_API_KEY env var) for real grounded answers.]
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
