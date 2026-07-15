using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;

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

/// <summary>
/// Deterministic offline embeddings for dev/CI/no-key. Feature-hashes the text into a fixed
/// unit vector: identical text yields an identical vector (cosine 1.0), similar text a high
/// cosine — enough for duplicate detection and semantic search to behave without a network.
/// Uses a stable (FNV-1a) hash, not string.GetHashCode, so vectors match across processes.
/// </summary>
public sealed class StubEmbeddingProvider : IEmbeddingProvider
{
    public const string ModelName = "stub-embedding";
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
