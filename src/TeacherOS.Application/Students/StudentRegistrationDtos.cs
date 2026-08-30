namespace TeacherOS.Application.Students;

public sealed record CreateRegistrationLinkRequest(
    string? Name,
    string? GradeLevel,
    Guid? GroupId,
    DateTime? ExpiresAtUtc,
    int? MaxUses,
    bool AutoApprove = false);

public sealed record RegistrationLinkDto(
    Guid Id,
    string? Name,
    string? GradeLevel,
    Guid? GroupId,
    string? GroupName,
    string Url,
    DateTime? ExpiresAtUtc,
    int? MaxUses,
    int UsesCount,
    int PendingCount,
    bool AutoApprove,
    bool IsRevoked,
    bool IsExpired,
    DateTime CreatedAtUtc);

/// <summary>What the public signup form needs to render: whose center this is (both
/// languages) and the presets baked into the link.</summary>
public sealed record RegistrationLinkInfoDto(
    string CenterName,
    string? CenterNameAr,
    string? GradeLevel,
    string? GroupName);

public sealed record StudentSignupRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string? GradeLevel,
    string PhoneNumber,
    string? ParentName,
    string? ParentPhoneNumber,
    string Password);

/// <summary>The signup outcome the student must save: the auto-generated login email.
/// AutoApproved signups can sign in right away; the rest stay locked until the teacher
/// approves. Either way no tokens are issued here — the student goes through login.</summary>
public sealed record SignupResultDto(
    string LoginEmail,
    string CenterName,
    string? CenterNameAr,
    bool AutoApproved = false);

public sealed record PendingSignupDto(
    Guid StudentId,
    string FullName,
    string? FullNameAr,
    string? GradeLevel,
    string? PhoneNumber,
    string? LoginEmail,
    string? LinkName,
    string? GroupName,
    DateTime SubmittedAtUtc);

/// <summary>EnrolledInGroup is false when the link had no preset group, or the group
/// turned out full or inactive at approval time (the approval itself still succeeds).</summary>
public sealed record ApproveSignupResultDto(
    StudentDto Student,
    bool EnrolledInGroup);
