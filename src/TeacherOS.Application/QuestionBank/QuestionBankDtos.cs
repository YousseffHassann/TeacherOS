using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

/// <summary>One selectable option produced by the extraction stage.</summary>
public sealed record ExtractedChoiceDto(string Text, bool IsCorrect);

/// <summary>
/// A single question as understood by the AI, before it is persisted to the bank. The
/// classification fields (subject/lesson/topic/bloom/tags) are best-effort hints here and
/// are refined by the classification stage; they carry names, not ids, at this point.
/// <paramref name="ImageMarkers"/> holds the document-wide <c>[IMAGE:n]</c> marker numbers of
/// the figures the model tied to this question (empty when it has none).
/// </summary>
public sealed record ExtractedQuestionDto(
    string QuestionText,
    BankQuestionType QuestionType,
    QuestionDifficulty Difficulty,
    decimal Marks,
    string? CorrectAnswer,
    string? Explanation,
    int? EstimatedTimeSeconds,
    BloomLevel? BloomLevel,
    string? Subject,
    string? Lesson,
    string? Topic,
    IReadOnlyList<string> Tags,
    IReadOnlyList<ExtractedChoiceDto> Choices,
    IReadOnlyList<int> ImageMarkers);

/// <summary>The outcome of running extraction over one document's text.</summary>
public sealed record QuestionExtractionResult(
    IReadOnlyList<ExtractedQuestionDto> Questions,
    string ModelName)
{
    /// <summary>The whole document was read by layout, with no AI involved.</summary>
    public bool UsedBuiltInReader { get; init; }

    /// <summary>How many sections the AI failed on, read by layout instead.</summary>
    public int SectionsWithoutAi { get; init; }
}

/// <summary>An extracted question paired with its embedding and the duplicate-screening verdict.</summary>
public sealed record ScreenedQuestion(
    ExtractedQuestionDto Question,
    float[] Embedding,
    string EmbeddingModel,
    bool IsDuplicate,
    Guid? DuplicateOfId);

/// <summary>How many screened questions were saved vs. dropped as near-duplicates.</summary>
public sealed record SaveScreenedResult(int Saved, int Duplicates);

/// <summary>A single problem found while validating an extracted question.</summary>
public sealed record QuestionValidationIssue(int QuestionIndex, string Field, string Message);

/// <summary>Validation outcome for a batch of extracted questions.</summary>
public sealed record QuestionValidationResult(bool IsValid, IReadOnlyList<QuestionValidationIssue> Issues);

// --- Manual authoring DTOs ---

/// <summary>One selectable option on a teacher-authored question.</summary>
public sealed record CreateQuestionChoiceDto(string Text, bool IsCorrect);

/// <summary>
/// A question a teacher writes by hand, straight into the bank — the manual counterpart to the
/// document-extraction path. Topic and tags carry names (resolved/created like the extracted path);
/// choices apply to <see cref="BankQuestionType.Mcq"/>/<see cref="BankQuestionType.Matching"/>/<see cref="BankQuestionType.Ordering"/>.
/// </summary>
public sealed record CreateQuestionRequest(
    Guid SubjectId,
    string QuestionText,
    BankQuestionType QuestionType,
    QuestionDifficulty Difficulty,
    decimal Marks,
    string? CorrectAnswer,
    string? Explanation,
    int? EstimatedTimeSeconds,
    BloomLevel? BloomLevel,
    string? GradeLevel,
    string? TopicName,
    IReadOnlyList<string>? Tags,
    IReadOnlyList<CreateQuestionChoiceDto>? Choices);

/// <summary>Sets a question's answer during review: the correct option(s) for multiple choice,
/// "true"/"false" for true/false, the expected answer for everything else.</summary>
public sealed record SetQuestionAnswerRequest(IReadOnlyList<Guid>? ChoiceIds, string? CorrectAnswer);

// --- Bank query / review DTOs ---

public sealed record QuestionSearchRequest(
    int Page = 1,
    int PageSize = 20,
    Guid? SubjectId = null,
    Guid? TopicId = null,
    BankQuestionType? QuestionType = null,
    QuestionDifficulty? Difficulty = null,
    QuestionReviewStatus? ReviewStatus = null,
    Guid? TagId = null,
    string? Search = null);

public sealed record QuestionSummaryDto(
    Guid Id,
    string QuestionText,
    BankQuestionType QuestionType,
    QuestionDifficulty Difficulty,
    decimal Marks,
    QuestionReviewStatus ReviewStatus,
    Guid SubjectId,
    string SubjectName,
    string? TopicName,
    IReadOnlyList<string> Tags,
    int ImageCount);

public sealed record QuestionChoiceDto(Guid Id, string ChoiceText, bool IsCorrect, int DisplayOrder);

/// <summary>A figure attached to a question. <paramref name="Url"/> is a short-lived tokened
/// stream link built server-side — the storage path itself never leaves the server.</summary>
public sealed record QuestionImageDto(Guid Id, string? Caption, int DisplayOrder, string Url);

public sealed record QuestionDetailDto(
    Guid Id,
    string QuestionText,
    BankQuestionType QuestionType,
    QuestionDifficulty Difficulty,
    decimal Marks,
    BloomLevel? BloomLevel,
    string? CorrectAnswer,
    string? Explanation,
    int? EstimatedTimeSeconds,
    QuestionReviewStatus ReviewStatus,
    QuestionSource Source,
    Guid SubjectId,
    string SubjectName,
    Guid? TopicId,
    string? TopicName,
    string? GradeLevel,
    Guid? DocumentUploadId,
    IReadOnlyList<QuestionChoiceDto> Choices,
    IReadOnlyList<string> Tags,
    IReadOnlyList<QuestionImageDto> Images);

public sealed record DocumentUploadDto(
    Guid Id,
    string FileName,
    DocumentType DocumentType,
    long FileSizeBytes,
    DocumentProcessingStatus Status,
    string? StatusDetail,
    int ExtractedQuestionCount,
    Guid? SubjectId,
    string? GradeLevel,
    DateTime CreatedAtUtc);
