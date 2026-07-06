namespace TeacherOS.Application.Auth;

public sealed record RegisterRequest(
    string FirstName,
    string LastName,
    string Email,
    string Password,
    string TenantName);

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record UserSummaryDto(
    Guid Id,
    string FullName,
    string Email,
    IReadOnlyCollection<string> Roles,
    Guid? TenantId);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    int ExpiresIn,
    UserSummaryDto User);
