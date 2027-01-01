using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

public interface IQuestionSemanticService
{
    /// <summary>Embeds each extracted question (text + choices) in one batch.</summary>
    Task<IReadOnlyList<EmbeddingResult>> EmbedQuestionsAsync(IReadOnlyList<ExtractedQuestionDto> questions, CancellationToken ct = default);

    /// <summary>Flags each question as a near-duplicate (cosine ≥ threshold) of an existing bank
    /// question in the same subject or of an earlier accepted question in the same batch. The
    /// current document's own questions are excluded so a re-run doesn't self-flag.</summary>
    Task<IReadOnlyList<ScreenedQuestion>> ScreenAsync(
        IReadOnlyList<ExtractedQuestionDto> questions,
        IReadOnlyList<EmbeddingResult> embeddings,
        Guid subjectId,
        Guid documentUploadId,
        CancellationToken ct = default);

    /// <summary>Ranks bank questions by semantic similarity to a free-text query.</summary>
    Task<PagedResult<QuestionSummaryDto>> SemanticSearchAsync(string query, Guid? subjectId, int topK, CancellationToken ct = default);
}

public sealed class QuestionSemanticService(
    IEmbeddingProvider embeddingProvider,
    IRepository<Question> questions) : IQuestionSemanticService
{
    /// <summary>Cosine at/above which two questions are treated as the same (spec: &gt;95%).</summary>
    public const double DuplicateThreshold = 0.95;

    public Task<IReadOnlyList<EmbeddingResult>> EmbedQuestionsAsync(IReadOnlyList<ExtractedQuestionDto> input, CancellationToken ct = default) =>
        embeddingProvider.EmbedBatchAsync(input.Select(EmbedText).ToList(), ct);

    public async Task<IReadOnlyList<ScreenedQuestion>> ScreenAsync(
        IReadOnlyList<ExtractedQuestionDto> input,
        IReadOnlyList<EmbeddingResult> embeddings,
        Guid subjectId,
        Guid documentUploadId,
        CancellationToken ct = default)
    {
        if (input.Count == 0) return [];

        var existing = await questions.Query()
            .Where(q => q.SubjectId == subjectId && q.Embedding != null && q.DocumentUploadId != documentUploadId)
            .Select(q => new { q.Id, q.Embedding })
            .ToListAsync(ct);
        var existingVectors = existing.Select(e => (e.Id, Vector: Unpack(e.Embedding!))).ToList();

        // Offline vectors only count shared words, so "5 + 3" and "5 - 3", or two long statements one
        // word apart, look identical. Dropping a question on that evidence would lose it silently:
        // without real embeddings, only the same text is a duplicate.
        if (embeddingProvider.IsOffline) return await ScreenByTextAsync(input, embeddings, subjectId, documentUploadId, ct);

        var acceptedVectors = new List<float[]>();
        var results = new List<ScreenedQuestion>(input.Count);
        for (var i = 0; i < input.Count; i++)
        {
            var vector = embeddings[i].Vector;

            Guid? duplicateOfId = null;
            var best = 0.0;
            foreach (var candidate in existingVectors)
            {
                var similarity = Cosine(vector, candidate.Vector);
                if (similarity > best) { best = similarity; duplicateOfId = candidate.Id; }
            }
            foreach (var accepted in acceptedVectors)
            {
                var similarity = Cosine(vector, accepted);
                if (similarity > best) { best = similarity; duplicateOfId = null; } // within this batch
            }

            var isDuplicate = best >= DuplicateThreshold;
            if (!isDuplicate) acceptedVectors.Add(vector);
            results.Add(new ScreenedQuestion(input[i], vector, embeddings[i].Model, isDuplicate, isDuplicate ? duplicateOfId : null));
        }
        return results;
    }

    private async Task<IReadOnlyList<ScreenedQuestion>> ScreenByTextAsync(
        IReadOnlyList<ExtractedQuestionDto> input, IReadOnlyList<EmbeddingResult> embeddings,
        Guid subjectId, Guid documentUploadId, CancellationToken ct)
    {
        var existing = await questions.Query()
            .Where(q => q.SubjectId == subjectId && q.DocumentUploadId != documentUploadId)
            .Select(q => new { q.Id, q.QuestionText, Choices = q.Choices.OrderBy(c => c.DisplayOrder).Select(c => c.ChoiceText).ToList() })
            .ToListAsync(ct);
        var seen = new Dictionary<string, Guid?>();
        foreach (var q in existing) seen.TryAdd(TextKey(q.QuestionText, q.Choices), q.Id);

        return input.Select((question, i) =>
        {
            var key = TextKey(question.QuestionText, question.Choices.Select(c => c.Text));
            var isDuplicate = seen.TryGetValue(key, out var duplicateOf);
            if (!isDuplicate) seen[key] = null;
            return new ScreenedQuestion(question, embeddings[i].Vector, embeddings[i].Model, isDuplicate, duplicateOf);
        }).ToList();
    }

    private static string TextKey(string question, IEnumerable<string> choices) =>
        string.Join('|', choices.Prepend(question)
            .Select(t => string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant()));

    public async Task<PagedResult<QuestionSummaryDto>> SemanticSearchAsync(string query, Guid? subjectId, int topK, CancellationToken ct = default)
    {
        topK = Math.Clamp(topK, 1, 100);
        if (string.IsNullOrWhiteSpace(query))
            return new PagedResult<QuestionSummaryDto>([], 1, topK, 0);

        var queryVector = (await embeddingProvider.EmbedAsync(query, ct)).Vector;

        var candidatesQuery = questions.Query().Where(q => q.Embedding != null);
        if (subjectId is { } sid) candidatesQuery = candidatesQuery.Where(q => q.SubjectId == sid);

        var candidates = await candidatesQuery
            .Select(q => new
            {
                q.Id, q.Embedding, q.QuestionText, q.QuestionType, q.Difficulty, q.Marks, q.ReviewStatus,
                q.SubjectId, SubjectName = q.Subject!.Name, TopicName = q.Topic!.Name,
                Tags = q.Tags.Select(t => t.Tag!.Name).ToList(),
                ImageCount = q.Images.Count,
            })
            .ToListAsync(ct);

        var ranked = candidates
            .Select(c => (Candidate: c, Score: Cosine(queryVector, Unpack(c.Embedding!))))
            .OrderByDescending(x => x.Score)
            .Take(topK)
            .Select(x => new QuestionSummaryDto(
                x.Candidate.Id, x.Candidate.QuestionText, x.Candidate.QuestionType, x.Candidate.Difficulty,
                x.Candidate.Marks, x.Candidate.ReviewStatus, x.Candidate.SubjectId, x.Candidate.SubjectName,
                x.Candidate.TopicName, x.Candidate.Tags, x.Candidate.ImageCount))
            .ToList();

        return new PagedResult<QuestionSummaryDto>(ranked, 1, topK, ranked.Count);
    }

    private static string EmbedText(ExtractedQuestionDto q) =>
        q.Choices.Count == 0
            ? q.QuestionText
            : q.QuestionText + " " + string.Join(" ", q.Choices.Select(c => c.Text));

    // --- vector helpers (float32 little-endian blob <-> float[]) ---

    public static byte[] Pack(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static float[] Unpack(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
        return vector;
    }

    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * (double)b[i];
            normA += a[i] * (double)a[i];
            normB += b[i] * (double)b[i];
        }
        return normA == 0 || normB == 0 ? 0 : dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }
}
