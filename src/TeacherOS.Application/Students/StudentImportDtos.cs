namespace TeacherOS.Application.Students;

/// <summary>One staged row as the review table shows it.</summary>
public sealed record StudentImportRowDto(
    Guid Id,
    int RowNumber,
    string Status,
    string? FirstName,
    string? LastName,
    string? FirstNameAr,
    string? LastNameAr,
    string? GradeLevel,
    string? Gender,
    string? PhoneNumber,
    string? ExternalCode,
    /// <summary>The English name was generated, not read from the sheet — the UI flags it so the
    /// teacher checks it before committing.</summary>
    bool NameEnTransliterated,
    bool NameArTransliterated,
    /// <summary>A leading zero was restored on a phone Excel had stored as a number.</summary>
    bool PhoneRepaired,
    string? ErrorMessage,
    Guid? CreatedStudentId);

public sealed record StudentImportCountsDto(
    int Total,
    int Ready,
    int Invalid,
    int Duplicate,
    int Created,
    int Failed,
    int Skipped);

public sealed record StudentImportBatchDto(
    Guid Id,
    string FileName,
    string Status,
    StudentImportCountsDto Counts,
    /// <summary>Headers we did not recognize, so the teacher can see what was NOT imported
    /// instead of assuming every column was understood.</summary>
    IReadOnlyList<string> UnmappedHeaders,
    IReadOnlyList<StudentImportRowDto> Rows,
    DateTime CreatedAtUtc,
    DateTime? CommittedAtUtc,
    /// <summary>This exact file had already been uploaded; the existing batch was returned rather
    /// than a second one created.</summary>
    bool AlreadyUploaded);

/// <summary>Teacher edits to one staged row during review. Re-validated on save.</summary>
public sealed record UpdateStudentImportRowRequest(
    string? FirstName,
    string? LastName,
    string? FirstNameAr,
    string? LastNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    string? ExternalCode,
    string? Gender = null);

/// <summary>
/// Commit arguments. Carries row NUMBERS, never student data — the assistant tool that exposes
/// this must not have a field an injected spreadsheet cell could steer.
/// </summary>
public sealed record CommitStudentImportRequest(IReadOnlyList<int>? SkipRowNumbers = null);
