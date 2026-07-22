using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Knowledge;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Knowledge;

public sealed record KnowledgeDocumentDto(
    Guid Id, Guid CourseId, string FileName, KnowledgeDocumentStatus Status,
    string? StatusDetail, int ChunkCount, DateTime CreatedAtUtc);

/// <summary>Teacher-side knowledge base: upload course materials, ingest, list, remove.</summary>
public interface IKnowledgeBaseService
{
    Task<KnowledgeDocumentDto> CreateUploadAsync(
        Stream content, string fileName, DocumentType documentType, long sizeBytes,
        Guid courseId, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeDocumentDto>> ListAsync(Guid courseId, CancellationToken ct = default);
    Task DeleteAsync(Guid documentId, CancellationToken ct = default);
    /// <summary>Background ingestion: parse → chunk → embed → Ready.</summary>
    Task ProcessAsync(Guid documentId, CancellationToken ct = default);
}

public sealed class KnowledgeBaseService(
    IRepository<KnowledgeDocument> documents,
    IRepository<KnowledgeChunk> chunks,
    IRepository<Course> courses,
    IFileStorage fileStorage,
    IDocumentTextExtractor textExtractor,
    IEmbeddingProvider embeddings,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser) : IKnowledgeBaseService
{
    /// <summary>Chunk budget in characters — big enough for context, small enough to embed well.</summary>
    private const int ChunkBudget = 1500;
    private const long MaxFileSizeBytes = 50 * 1024 * 1024;

    public async Task<KnowledgeDocumentDto> CreateUploadAsync(
        Stream content, string fileName, DocumentType documentType, long sizeBytes,
        Guid courseId, CancellationToken ct = default)
    {
        var tenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(
            ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        if (sizeBytes > MaxFileSizeBytes)
            throw new ConflictException(ValidationMessages.L(
                "The file is larger than 50 MB.", "حجم الملف أكبر من ٥٠ ميجابايت."));

        _ = await courses.Query().FirstOrDefaultAsync(c => c.Id == courseId, ct)
            ?? throw new NotFoundException(nameof(Course), courseId);

        var extension = Path.GetExtension(fileName);
        var storagePath = await fileStorage.SaveAsync(
            "knowledge", string.IsNullOrWhiteSpace(extension) ? ".bin" : extension, content, ct);

        var document = new KnowledgeDocument
        {
            TenantId = tenantId,
            CourseId = courseId,
            FileName = fileName,
            StoragePath = storagePath,
            ContentType = documentType.ToString(),
        };
        await documents.AddAsync(document, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(document);
    }

    public async Task<IReadOnlyList<KnowledgeDocumentDto>> ListAsync(Guid courseId, CancellationToken ct = default) =>
        await documents.Query()
            .Where(d => d.CourseId == courseId)
            .OrderByDescending(d => d.CreatedAtUtc)
            .Select(d => new KnowledgeDocumentDto(
                d.Id, d.CourseId, d.FileName, d.Status, d.StatusDetail, d.ChunkCount, d.CreatedAtUtc))
            .ToListAsync(ct);

    public async Task DeleteAsync(Guid documentId, CancellationToken ct = default)
    {
        var document = await documents.Query().FirstOrDefaultAsync(d => d.Id == documentId, ct)
            ?? throw new NotFoundException(nameof(KnowledgeDocument), documentId);
        // Soft delete hides the document; the chunks (full extracted text + vectors)
        // are hard-deleted — "remove this material" must actually remove the content.
        document.IsDeleted = true;
        var ownedChunks = await chunks.Query()
            .Where(c => c.KnowledgeDocumentId == document.Id).ToListAsync(ct);
        foreach (var chunk in ownedChunks) chunks.Remove(chunk);
        await unitOfWork.SaveChangesAsync(ct);
        if (fileStorage.Exists(document.StoragePath)) fileStorage.Delete(document.StoragePath);
    }

    public async Task ProcessAsync(Guid documentId, CancellationToken ct = default)
    {
        // Deleted while queued: nothing to do (do NOT throw — Hangfire would retry).
        var document = await documents.Query().FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null) return;

        try
        {
            // Idempotent under Hangfire's at-least-once semantics: a re-run REPLACES
            // the document's chunks instead of appending a duplicate set.
            var stale = await chunks.Query()
                .Where(c => c.KnowledgeDocumentId == document.Id).ToListAsync(ct);
            foreach (var chunk in stale) chunks.Remove(chunk);

            document.Status = KnowledgeDocumentStatus.Parsing;
            document.StatusDetail = null;
            await unitOfWork.SaveChangesAsync(ct);

            var documentType = Enum.TryParse<DocumentType>(document.ContentType, out var parsed)
                ? parsed
                : DocumentType.Text;
            string text;
            await using (var stream = File.OpenRead(fileStorage.GetPhysicalPath(document.StoragePath)))
                text = await textExtractor.ExtractTextAsync(stream, documentType, document.FileName, ct);

            if (string.IsNullOrWhiteSpace(text))
                throw new ConflictException(ValidationMessages.L(
                    "No readable text was found in the document.", "لم يتم العثور على نص مقروء في المستند."));

            document.Status = KnowledgeDocumentStatus.Chunking;
            await unitOfWork.SaveChangesAsync(ct);
            var pieces = SplitIntoChunks(text, ChunkBudget);

            document.Status = KnowledgeDocumentStatus.Embedding;
            await unitOfWork.SaveChangesAsync(ct);
            // Providers cap batch sizes (Gemini: 100, OpenAI: 2048) — embed in slices.
            var vectors = new List<EmbeddingResult>(pieces.Count);
            const int embedBatch = 64;
            for (var offset = 0; offset < pieces.Count; offset += embedBatch)
            {
                var slice = pieces.Skip(offset).Take(embedBatch).ToList();
                vectors.AddRange(await embeddings.EmbedBatchAsync(slice, ct));
            }
            if (vectors.Count != pieces.Count)
                throw new InvalidOperationException(
                    $"Embedding count mismatch: {pieces.Count} chunks, {vectors.Count} vectors.");

            for (var i = 0; i < pieces.Count; i++)
            {
                await chunks.AddAsync(new KnowledgeChunk
                {
                    KnowledgeDocumentId = document.Id,
                    CourseId = document.CourseId,
                    Index = i,
                    Text = pieces[i],
                    Embedding = KnowledgeVectors.Pack(vectors[i].Vector),
                }, ct);
            }

            document.ChunkCount = pieces.Count;
            document.EmbeddingModel = vectors.Count > 0 ? vectors[0].Model : null;
            document.Status = KnowledgeDocumentStatus.Ready;
            document.StatusDetail = null;
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            unitOfWork.DiscardChanges();
            var fresh = await documents.Query().FirstOrDefaultAsync(d => d.Id == documentId, ct);
            if (fresh is not null)
            {
                fresh.Status = KnowledgeDocumentStatus.Failed;
                // Raw exception text can leak server paths/provider payloads to the UI:
                // only curated user-facing messages pass through.
                fresh.StatusDetail = ex is ConflictException
                    ? ex.Message
                    : ValidationMessages.L(
                        "Processing failed — check the file and try uploading again.",
                        "فشلت المعالجة — تحقق من الملف وحاول رفعه مرة أخرى.");
                await unitOfWork.SaveChangesAsync(ct);
            }
            throw;
        }
    }

    /// <summary>Line-boundary splitting (same approach as the question-bank chunker): a
    /// chunk never breaks mid-line unless a single line exceeds the budget.</summary>
    internal static List<string> SplitIntoChunks(string text, int budget)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (current.Length > 0 && current.Length + line.Length + 1 > budget)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            if (line.Length > budget)
            {
                for (var i = 0; i < line.Length; i += budget)
                    result.Add(line.Substring(i, Math.Min(budget, line.Length - i)));
                continue;
            }
            if (current.Length > 0) current.Append('\n');
            current.Append(line);
        }
        if (current.Length > 0) result.Add(current.ToString().Trim());
        return result.Where(c => c.Length > 0).ToList();
    }

    private static KnowledgeDocumentDto ToDto(KnowledgeDocument d) =>
        new(d.Id, d.CourseId, d.FileName, d.Status, d.StatusDetail, d.ChunkCount, d.CreatedAtUtc);
}

/// <summary>float32 little-endian blob helpers (same layout as the question bank's).</summary>
public static class KnowledgeVectors
{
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
