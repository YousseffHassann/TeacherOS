using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Domain.QuestionBank;

/// <summary>The question formats the bank can hold. Superset of the exam engine's
/// <see cref="Assessments.QuestionType"/>; exam generation maps these down to the four
/// formats the attempt/grading flow understands.</summary>
public enum BankQuestionType
{
    Mcq = 1,
    TrueFalse = 2,
    FillBlank = 3,
    ShortAnswer = 4,
    Essay = 5,
    Matching = 6,
    Ordering = 7,
    Programming = 8,
    Mathematical = 9
}

public enum QuestionDifficulty
{
    Easy = 1,
    Medium = 2,
    Hard = 3
}

/// <summary>Bloom's taxonomy cognitive level, assigned by the classification stage.</summary>
public enum BloomLevel
{
    Remember = 1,
    Understand = 2,
    Apply = 3,
    Analyze = 4,
    Evaluate = 5,
    Create = 6
}

/// <summary>How a question entered the bank.</summary>
public enum QuestionSource
{
    Manual = 1,
    Extracted = 2
}

/// <summary>A teacher must approve extracted questions before they are searchable.</summary>
public enum QuestionReviewStatus
{
    PendingReview = 1,
    Approved = 2,
    Rejected = 3
}

/// <summary>
/// A reusable question in the bank — independent of any single exam. Exam generation
/// composes these into <see cref="Assessments.Exam"/>/<see cref="Assessments.ExamQuestion"/>.
/// </summary>
public class Question : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid? LessonId { get; set; }
    public Guid? TopicId { get; set; }

    /// <summary>Free-text grade band (e.g. "Grade 11"), matching how grade is modelled on
    /// the student; there is no Grade entity in this system.</summary>
    public string? GradeLevel { get; set; }

    public required string QuestionText { get; set; }
    public BankQuestionType QuestionType { get; set; }
    public QuestionDifficulty Difficulty { get; set; } = QuestionDifficulty.Medium;
    public decimal Marks { get; set; } = 1;
    public BloomLevel? BloomLevel { get; set; }

    /// <summary>The expected answer for question types that don't carry it in
    /// <see cref="Choices"/>: "true"/"false" for TrueFalse, the accepted text for
    /// FillBlank/ShortAnswer. Null for choice-based and open (Essay) questions.</summary>
    public string? CorrectAnswer { get; set; }

    public string? Explanation { get; set; }

    /// <summary>Suggested time to answer, in seconds (used by exam generation to balance duration).</summary>
    public int? EstimatedTimeSeconds { get; set; }

    public QuestionSource Source { get; set; } = QuestionSource.Manual;
    public QuestionReviewStatus ReviewStatus { get; set; } = QuestionReviewStatus.Approved;

    /// <summary>Set when the question was extracted from an uploaded document (provenance).</summary>
    public Guid? DocumentUploadId { get; set; }

    // --- Semantic layer (populated by the embedding stage; nullable until then) ---

    /// <summary>Embedding vector packed as little-endian float32 bytes. Null until embedded.
    /// Kept as a blob so the current SQL Server provider stores it without a native vector
    /// type; duplicate detection unpacks and compares in-memory over tenant/subject candidates.</summary>
    public byte[]? Embedding { get; set; }

    /// <summary>The embedding model that produced <see cref="Embedding"/> (e.g. "text-embedding-3-small").</summary>
    public string? EmbeddingModel { get; set; }
    public int? EmbeddingDimensions { get; set; }

    public bool IsDeleted { get; set; }

    public Subject? Subject { get; set; }
    public Lesson? Lesson { get; set; }
    public Topic? Topic { get; set; }
    public DocumentUpload? DocumentUpload { get; set; }
    public ICollection<QuestionChoice> Choices { get; set; } = new List<QuestionChoice>();
    public ICollection<QuestionImage> Images { get; set; } = new List<QuestionImage>();
    public ICollection<QuestionTag> Tags { get; set; } = new List<QuestionTag>();
}

/// <summary>A selectable option for MCQ / matching / ordering / true-false questions.</summary>
public class QuestionChoice : BaseEntity
{
    public Guid QuestionId { get; set; }
    public required string ChoiceText { get; set; }
    public bool IsCorrect { get; set; }
    public int DisplayOrder { get; set; }

    public Question? Question { get; set; }
}

/// <summary>A figure/diagram attached to a question, stored via the private file storage.</summary>
public class QuestionImage : BaseEntity
{
    public Guid QuestionId { get; set; }

    /// <summary>Storage-relative path returned by <c>IFileStorage.SaveAsync</c> — never a public URL.</summary>
    public required string StoragePath { get; set; }
    public string? Caption { get; set; }
    public int DisplayOrder { get; set; }

    public Question? Question { get; set; }
}

/// <summary>A curriculum topic under a subject (and optionally a lesson) — finer than a lesson.</summary>
public class Topic : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid? LessonId { get; set; }
    public required string Name { get; set; }
    public bool IsDeleted { get; set; }

    public Subject? Subject { get; set; }
    public Lesson? Lesson { get; set; }
}

/// <summary>A free-form label (e.g. "OOP", "C#"), unique per tenant, shared across questions.</summary>
public class Tag : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
}

/// <summary>Join row linking a question to a tag (many-to-many).</summary>
public class QuestionTag : BaseEntity
{
    public Guid QuestionId { get; set; }
    public Guid TagId { get; set; }

    public Question? Question { get; set; }
    public Tag? Tag { get; set; }
}
