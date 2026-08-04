using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Students;

public enum StudentImportStatus
{
    /// <summary>Parsed and staged; the teacher is reviewing. Nothing has been written.</summary>
    Draft = 1,
    /// <summary>Claimed by a commit. Guards against a double-approve creating everyone twice.</summary>
    Committing = 2,
    Committed = 3,
    Discarded = 4,
}

public enum StudentImportRowStatus
{
    /// <summary>Passes validation; will be created on commit.</summary>
    Ready = 1,
    /// <summary>Failed validation. Carries <see cref="StudentImportRow.ErrorMessage"/>.</summary>
    Invalid = 2,
    /// <summary>Matches a student that already exists, or an earlier row in the same sheet.</summary>
    Duplicate = 3,
    Created = 4,
    /// <summary>Was Ready, but creation failed at commit time.</summary>
    Failed = 5,
    /// <summary>The teacher unticked it before committing.</summary>
    Skipped = 6,
}

/// <summary>
/// One uploaded roster, held between parse and commit so the rows the teacher approved are
/// provably the rows that get written — re-parsing at commit time could not promise that.
/// </summary>
public class StudentImportBatch : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    /// <summary>Who uploaded it. A batch is only ever visible to its own uploader.</summary>
    public Guid UploadedByUserId { get; set; }
    public required string FileName { get; set; }
    /// <summary>Versioned SHA-256 fingerprint of the uploaded bytes. Re-dropping a file under the
    /// same mapping rules returns the original batch, while a mapping upgrade reparses it.</summary>
    public required string ContentHash { get; set; }
    public StudentImportStatus Status { get; set; } = StudentImportStatus.Draft;
    /// <summary>Headers we could not map, so the teacher can see what was NOT imported rather
    /// than assuming a column was silently understood.</summary>
    public string? UnmappedHeadersJson { get; set; }
    public DateTime? CommittedAtUtc { get; set; }

    public ICollection<StudentImportRow> Rows { get; set; } = new List<StudentImportRow>();
}

/// <summary>One data row of the sheet, already mapped onto the create-student fields and
/// validated. Editable by the teacher during review.</summary>
public class StudentImportRow : BaseEntity
{
    public Guid BatchId { get; set; }
    public StudentImportBatch? Batch { get; set; }

    /// <summary>1-based row number in the original sheet, so an error points at Excel.</summary>
    public int RowNumber { get; set; }
    public StudentImportRowStatus Status { get; set; } = StudentImportRowStatus.Ready;

    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? FirstNameAr { get; set; }
    public string? LastNameAr { get; set; }
    public string? GradeLevel { get; set; }
    public string? Gender { get; set; }
    public string? PhoneNumber { get; set; }
    /// <summary>Optional student code read from the roster and passed to <see cref="Student.ExternalCode"/>.</summary>
    public string? ExternalCode { get; set; }

    /// <summary>Which name fields were filled in by transliteration rather than read from the
    /// sheet — the review table flags these so the teacher checks them before committing.</summary>
    public bool NameEnTransliterated { get; set; }
    public bool NameArTransliterated { get; set; }
    /// <summary>Set when a leading zero was restored on a phone Excel had stored as a number.</summary>
    public bool PhoneRepaired { get; set; }

    /// <summary>Bilingual, already localized at staging time.</summary>
    public string? ErrorMessage { get; set; }
    /// <summary>Set once the row is committed, making a resumed/retried commit a no-op.</summary>
    public Guid? CreatedStudentId { get; set; }
}
