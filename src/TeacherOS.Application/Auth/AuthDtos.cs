namespace TeacherOS.Application.Auth;

public sealed record RegisterRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string Email,
    string Password,
    string TenantName,
    string TenantNameAr);

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record UserSummaryDto(
    Guid Id,
    string FullName,
    string? FullNameAr,
    string Email,
    IReadOnlyCollection<string> Roles,
    Guid? TenantId,
    bool MustChangePassword = false);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    int ExpiresIn,
    UserSummaryDto User);

/// <summary>Registration no longer signs in: the center awaits platform-admin approval.</summary>
public sealed record RegisterResultDto(bool PendingApproval);

public sealed record ForgotPasswordRequest(string Email);

/// <summary>Either <paramref name="Token"/> (email link) or <paramref name="Email"/> +
/// <paramref name="Code"/> (Telegram code) identifies the reset request.</summary>
public sealed record ResetPasswordRequest(string? Token, string? Email, string? Code, string NewPassword);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>The email is the login identity, so changing it re-proves the password.</summary>
public sealed record ChangeEmailRequest(string NewEmail, string CurrentPassword);

public sealed record TelegramStatusDto(bool Configured, bool Linked, string? BotUsername);

public sealed record TelegramLinkCodeDto(string Code, string DeepLink, int ExpiresInMinutes);
