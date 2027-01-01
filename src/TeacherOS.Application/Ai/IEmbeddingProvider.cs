namespace TeacherOS.Application.Ai;

/// <summary>An embedding vector and the model that produced it.</summary>
public sealed record EmbeddingResult(float[] Vector, string Model);

/// <summary>
/// The seam to the embeddings vendor (OpenAI text-embedding-3-*, or the deterministic offline
/// stub). Separate from <see cref="IAiCompletionProvider"/> because the completion provider may
/// be one that has no embeddings API (e.g. Anthropic).
/// </summary>
public interface IEmbeddingProvider
{
    /// <summary>True when vectors are offline word counts rather than real embeddings: good enough to
    /// rank a search, not to declare two questions the same.</summary>
    bool IsOffline => false;

    Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default);

    /// <summary>Embeds many texts in one request; order matches the input.</summary>
    Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default);
}
