using TeacherOS.Domain.Identity;

namespace TeacherOS.Application.Abstractions;

public sealed record AccessTokenResult(string Token, int ExpiresInSeconds);

/// <summary>Creates signed JWT access tokens.</summary>
public interface IJwtTokenService
{
    AccessTokenResult CreateAccessToken(User user, IReadOnlyCollection<string> roles);
}

/// <summary>Password hashing behind an abstraction so the algorithm can evolve.</summary>
public interface IPasswordHasherService
{
    string Hash(string password);
    bool Verify(string passwordHash, string providedPassword);
}

/// <summary>Renders an arbitrary payload as a QR code PNG.</summary>
public interface IQrCodeImageGenerator
{
    byte[] GeneratePng(string payload, int pixelsPerModule = 10);
}

/// <summary>Result of validating the product serial number from configuration.</summary>
public sealed record LicenseStatus(
    bool IsValid,
    string? Customer,
    DateTime? IssuedAtUtc,
    DateTime? ExpiresAtUtc,
    string? FailureReason)
{
    public int DaysRemaining => ExpiresAtUtc is { } exp
        ? Math.Max(0, (int)Math.Ceiling((exp - DateTime.UtcNow).TotalDays))
        : 0;
}

/// <summary>
/// Validates the application serial number (issued for 3-month periods and stored in
/// configuration). Implemented with asymmetric signature verification so serials
/// cannot be forged without the vendor's private key.
/// </summary>
public interface ILicenseService
{
    LicenseStatus GetStatus();
}
