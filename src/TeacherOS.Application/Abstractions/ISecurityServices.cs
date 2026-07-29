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
