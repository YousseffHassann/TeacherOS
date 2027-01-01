using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>OpenAI embeddings via the REST API (no SDK). Batches all inputs into one call.</summary>
public sealed class OpenAiEmbeddingProvider(IOptions<AiOptions> options) : IEmbeddingProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };

    public async Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default) =>
        (await EmbedBatchAsync([text], ct))[0];

    public async Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        if (texts.Count == 0) return [];

        var baseUrl = string.IsNullOrWhiteSpace(options.Value.BaseUrl)
            ? "https://api.openai.com/v1"
            : options.Value.BaseUrl.TrimEnd('/');
        var model = options.Value.EmbeddingModel;

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/embeddings");
        request.Headers.Authorization = new("Bearer", options.Value.ResolveEmbeddingApiKey());
        // Empty strings are rejected by the API; send a single space placeholder instead.
        request.Content = JsonContent.Create(new
        {
            model,
            input = texts.Select(t => string.IsNullOrWhiteSpace(t) ? " " : t).ToArray(),
        });

        using var response = await Http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if ((int)response.StatusCode == 429 && AiProviderErrors.IsDailyQuota(body))
            throw new AiQuotaExceededException();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Embedding request to {baseUrl} failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");

        using var json = JsonDocument.Parse(body);
        var modelName = json.RootElement.TryGetProperty("model", out var m) ? m.GetString() ?? model : model;
        // The API guarantees data is returned in input order (each item carries its index).
        var data = json.RootElement.GetProperty("data").EnumerateArray()
            .OrderBy(d => d.GetProperty("index").GetInt32())
            .Select(d => new EmbeddingResult(
                d.GetProperty("embedding").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray(),
                modelName))
            .ToList();
        return data;
    }
}

/// <summary>Gemini embeddings via the Google AI REST API (gemini-embedding-001). Groq has no
/// embeddings endpoint, so the question bank routes here when configured with a Google key.</summary>
public sealed class GeminiEmbeddingProvider(IOptions<AiOptions> options) : IEmbeddingProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };

    public async Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default) =>
        (await EmbedBatchAsync([text], ct))[0];

    public async Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(
        IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        if (texts.Count == 0) return [];

        // The OpenAI default (text-embedding-3-*) is not a Gemini model; fall back to the
        // Google embedding model rather than 404 on a stale config value.
        var model = string.IsNullOrWhiteSpace(options.Value.EmbeddingModel)
            || options.Value.EmbeddingModel.StartsWith("text-embedding-", StringComparison.OrdinalIgnoreCase)
            ? "gemini-embedding-001"
            : options.Value.EmbeddingModel;

        var url = "https://generativelanguage.googleapis.com/v1beta/models/" +
                  $"{model}:batchEmbedContents?key={options.Value.ResolveApiKey()}";
        var payload = new
        {
            requests = texts.Select(t => new
            {
                model = $"models/{model}",
                content = new { parts = new[] { new { text = string.IsNullOrWhiteSpace(t) ? " " : t } } }
            }).ToArray()
        };

        using var response = await Http.PostAsJsonAsync(url, payload, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if ((int)response.StatusCode == 429 && AiProviderErrors.IsDailyQuota(body))
            throw new AiQuotaExceededException();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Gemini embedding request failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");

        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("embeddings").EnumerateArray()
            .Select(e => new EmbeddingResult(
                e.GetProperty("values").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray(),
                model))
            .ToList();
    }
}

/// <summary>
/// Deterministic offline embeddings for dev/CI/no-key. Feature-hashes the text into a fixed
/// unit vector: identical text yields an identical vector (cosine 1.0), similar text a high
/// cosine — enough for duplicate detection and semantic search to behave without a network.
/// Uses a stable (FNV-1a) hash, not string.GetHashCode, so vectors match across processes.
/// </summary>
public sealed class StubEmbeddingProvider : IEmbeddingProvider
{
    public const string ModelName = "stub-embedding";

    public bool IsOffline => true;

    private const int Dimensions = 256;

    public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default) =>
        Task.FromResult(new EmbeddingResult(Embed(text), ModelName));

    public Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<EmbeddingResult>>(texts.Select(t => new EmbeddingResult(Embed(t), ModelName)).ToList());

    private static float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        foreach (var token in Tokenize(text))
        {
            var hash = Fnv1a(token);
            var index = (int)(hash % Dimensions);
            vector[index] += (hash & 1) == 0 ? 1f : -1f; // signed hashing curbs collision bias
        }

        var norm = (float)Math.Sqrt(vector.Sum(v => v * (double)v));
        if (norm > 0) for (var i = 0; i < vector.Length; i++) vector[i] /= norm;
        return vector;
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        var cleaned = new string((text ?? string.Empty)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray());
        return cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static uint Fnv1a(string token)
    {
        uint hash = 2166136261;
        foreach (var c in token)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash;
    }
}
