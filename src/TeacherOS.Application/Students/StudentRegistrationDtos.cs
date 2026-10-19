using TeacherOS.Domain.Parents;

namespace TeacherOS.Application.Students;

public sealed record CreateRegistrationLinkRequest(
    string? Name,
    string? GradeLevel,
    Guid? GroupId,
    DateTime? ExpiresAtUtc,
    int? MaxUses,
    bool AutoApprove = false,
    bool IsOnlineOnly = false,
    Guid? PaymentPlanId = null);

public sealed record RegistrationLinkDto(
    Guid Id,
    string? Name,
    string? GradeLevel,
    Guid? GroupId,
    string? GroupName,
    Guid? PaymentPlanId,
    string? PlanName,
    string Url,
    DateTime? ExpiresAtUtc,
    int? MaxUses,
    int UsesCount,
    int PendingCount,
    bool AutoApprove,
    bool IsOnlineOnly,
    bool IsRevoked,
    bool IsExpired,
    DateTime CreatedAtUtc);

/// <summary>What the public signup form needs to render: whose center this is (both
/// languages) and the presets baked into the link. IsOnlineOnly lets the form tell the
/// student up front that lessons unlock by paying from the portal.</summary>
public sealed record RegistrationLinkInfoDto(
    string CenterName,
    string? CenterNameAr,
    string? GradeLevel,
    string? GroupName,
    bool IsOnlineOnly = false);

public sealed record StudentSignupRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string? GradeLevel,
    string PhoneNumber,
    string? ParentName,
    string? ParentPhoneNumber,
    string Password,
    string? ParentEmail = null,
    RelationshipType ParentRelationship = RelationshipType.Guardian);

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
    DateTime SubmittedAtUtc,
    bool IsOnlineOnly = false,
    string? PlanName = null);

/// <summary>EnrolledInGroup is false when the link had no preset group, or the group
/// turned out full or inactive at approval time (the approval itself still succeeds).
/// SubscribedToPlan is false when the link had no preset plan or the plan has since been
/// deleted (the student already holding that plan counts as subscribed).</summary>
public sealed record ApproveSignupResultDto(
    StudentDto Student,
    bool EnrolledInGroup,
    bool SubscribedToPlan = false);
