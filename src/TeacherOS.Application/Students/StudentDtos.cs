namespace TeacherOS.Application.Students;

public sealed record CreateStudentRequest(
    string FirstName,
    string LastName,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode);

public sealed record UpdateStudentRequest(
    string FirstName,
    string LastName,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode,
    bool IsActive);

public sealed record StudentDto(
    Guid Id,
    string FirstName,
    string LastName,
    string FullName,
    string? GradeLevel,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Notes,
    string? ExternalCode,
    bool IsActive,
    DateTime EnrollmentDateUtc);

public sealed record StudentListItemDto(
    Guid Id,
    string FullName,
    string? GradeLevel,
    string? PhoneNumber,
    bool IsActive);

/// <summary>The student's QR pass for one calendar month.</summary>
public sealed record StudentQrCodeDto(
    Guid StudentId,
    string StudentName,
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
    string? GradeLevel);
