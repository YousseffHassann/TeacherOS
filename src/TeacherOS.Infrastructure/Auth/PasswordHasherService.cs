using Microsoft.AspNetCore.Identity;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Infrastructure.Auth;

/// <summary>
/// Wraps ASP.NET Core Identity's PBKDF2 hasher (v3 format: per-password salt,
/// 100k+ iterations) behind the application-level abstraction.
/// </summary>
public sealed class PasswordHasherService : IPasswordHasherService
{
    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly User Dummy = new()
    {
        FirstName = "-", LastName = "-", Email = "-", PasswordHash = "-"
    };

    public string Hash(string password) => Hasher.HashPassword(Dummy, password);

    public bool Verify(string passwordHash, string providedPassword) =>
        Hasher.VerifyHashedPassword(Dummy, passwordHash, providedPassword)
            is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
}
