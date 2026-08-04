using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Knowledge;

public enum KnowledgeDocumentStatus
{
    Uploaded = 1,
    Parsing = 2,
    Chunking = 3,
    Embedding = 4,
    Ready = 5,
    Failed = 6,
}

/// <summary>One uploaded course material in the RAG knowledge base (PDF/Word/text/image).</summary>
public class KnowledgeDocument : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public required string FileName { get; set; }
    public required string StoragePath { get; set; }
    public string? ContentType { get; set; }
    public KnowledgeDocumentStatus Status { get; set; } = KnowledgeDocumentStatus.Uploaded;
    /// <summary>Model that produced this document's chunk embeddings (mismatch detection).</summary>
    public string? EmbeddingModel { get; set; }
    /// <summary>Set when this material was imported from a lesson file (dedup + provenance).</summary>
    public Guid? SourceLessonResourceId { get; set; }
    public string? StatusDetail { get; set; }
    public int ChunkCount { get; set; }
    public bool IsDeleted { get; set; }
    public Course? Course { get; set; }
    public ICollection<KnowledgeChunk> Chunks { get; set; } = [];
}

/// <summary>A retrievable slice of a document with its embedding (packed float32).</summary>
public class KnowledgeChunk : BaseEntity
{
    public Guid KnowledgeDocumentId { get; set; }
    /// <summary>Denormalized for retrieval: answering scans one course's chunks.</summary>
    public Guid CourseId { get; set; }
    public int Index { get; set; }
    public required string Text { get; set; }
    public required byte[] Embedding { get; set; }
    public KnowledgeDocument? Document { get; set; }
}

/// <summary>A student's question and the grounded answer — audit trail and history.</summary>
public class KnowledgeQuestion : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid StudentId { get; set; }
    public required string Question { get; set; }
    public string? Answer { get; set; }
    /// <summary>JSON array of cited document file names.</summary>
    public string? SourcesJson { get; set; }
    /// <summary>False when the assistant refused because the materials don't cover it.</summary>
    public bool Grounded { get; set; }
    public string? ModelName { get; set; }
}
