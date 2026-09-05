using TeacherOS.Domain.Parents;

namespace TeacherOS.Application.Students;

/// <summary>One parent to attach while creating a student: either an existing parent
/// (<see cref="ParentId"/>) or a brand-new one described inline (FirstName/LastName + contact).</summary>
public sealed record CreateStudentParentLink(
    Guid? ParentId,
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    string? Email,
    RelationshipType RelationshipType,
    bool IsPrimaryContact);

public sealed record CreateStudentRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode,
    IReadOnlyList<CreateStudentParentLink>? Parents = null,
    bool IsOnlineOnly = false);

public sealed record UpdateStudentRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode,
    bool IsActive,
    bool IsOnlineOnly = false);

public sealed record StudentDto(
    Guid Id,
    string FirstName,
    string LastName,
    string? FirstNameAr,
    string? LastNameAr,
    string FullName,
    string? FullNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode,
    bool IsActive,
    DateTime EnrollmentDateUtc,
    bool IsOnlineOnly = false);

/// <summary>Returned once when a student is created: the student plus the login that was
/// auto-provisioned. The temporary password is present only in this create response (it is
/// never stored in the clear), so the operator can copy it if the WhatsApp send did not land.</summary>
public sealed record StudentCreatedDto(
    StudentDto Student,
    string? LoginEmail,
    string? TemporaryPassword,
    bool CredentialsSentWhatsApp);

/// <summary>Returned by the send-credentials action: the login email plus the password it was
/// just reset to (the student's phone number). Present only in this response — like the create
/// flow, the password is never stored in the clear — so the operator can share it manually if
/// the WhatsApp send did not land.</summary>
public sealed record StudentCredentialsDto(
    string Email,
    string Password,
    bool SentWhatsApp);

public sealed record StudentListItemDto(
    Guid Id,
    string FullName,
    string? FullNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    bool IsActive,
    bool IsOnlineOnly = false);

/// <summary>The student's QR pass for one calendar month.</summary>
public sealed record StudentQrCodeDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    string Token,
    int PeriodYear,
    int PeriodMonth,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    string PngBase64,
    bool PaymentCurrent = true);

public sealed record QrCheckinRequest(string Token);

public sealed record QrCheckinResult(
    bool IsValid,
    string? Reason,
    Guid? StudentId,
    string? StudentName,
    string? StudentNameAr,
    string? GradeLevel);

/// <summary>One student's pass on the bulk print sheet. Payment state is deliberately absent:
/// a card is printed once a month while fees change daily, and the scan itself enforces them.</summary>
public sealed record StudentQrCardDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    string? GradeLevel,
    string Token,
    string PngBase64);

/// <summary>Every printable pass of the current month plus the center identity (name and
/// logo) to print on each card — one request feeds the whole sheet.</summary>
public sealed record StudentQrCardSheetDto(
    string CenterName,
    string? CenterNameAr,
    string? LogoDataUrl,
    int PeriodYear,
    int PeriodMonth,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    IReadOnlyList<StudentQrCardDto> Cards);
