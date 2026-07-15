using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.QuestionBank;

/// <summary>The kind of source file a teacher uploaded for question extraction.</summary>
public enum DocumentType
{
    Pdf = 1,
    Docx = 2,
    Image = 3,
    Text = 4
}

/// <summary>
/// Stages of the extraction pipeline, in order. Surfaced to the UI over SignalR so the
/// teacher sees live progress (Uploading → Parsing → … → Completed/Failed).
/// </summary>
public enum DocumentProcessingStatus
{
    Uploaded = 1,
    Parsing = 2,
    Extracting = 3,
    Classifying = 4,
    Validating = 5,
    Embedding = 6,
    Deduplicating = 7,
    ReadyForReview = 8,
    Completed = 9,
    Failed = 10
}

/// <summary>
/// One uploaded document and the state of its extraction run. Extracted questions point
/// back here via <see cref="Question.DocumentUploadId"/> for provenance.
/// </summary>
public class DocumentUpload : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }

    /// <summary>Original file name as uploaded, for display only.</summary>
    public required string FileName { get; set; }

    /// <summary>Storage-relative path returned by <c>IFileStorage.SaveAsync</c>.</summary>
    public required string StoragePath { get; set; }

    public DocumentType DocumentType { get; set; }
    public long FileSizeBytes { get; set; }

    public DocumentProcessingStatus Status { get; set; } = DocumentProcessingStatus.Uploaded;

    /// <summary>Human-readable progress note or the error message when <see cref="Status"/> is Failed.</summary>
    public string? StatusDetail { get; set; }

    public int ExtractedQuestionCount { get; set; }

    // Optional teacher-provided hints that seed the classification stage.
    public Guid? SubjectId { get; set; }
    public string? GradeLevel { get; set; }

    public bool IsDeleted { get; set; }

    public Subject? Subject { get; set; }
    public ICollection<Question> Questions { get; set; } = new List<Question>();
}
