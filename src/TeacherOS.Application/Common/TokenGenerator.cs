using System.Security.Cryptography;
using System.Text;

namespace TeacherOS.Application.Common;

/// <summary>Opaque-token helpers shared by refresh tokens and student QR tokens.</summary>
public static class TokenGenerator
{
    /// <summary>Cryptographically random, URL-safe token.</summary>
    public static string CreateUrlSafeToken(int bytes = 32)
    {
        var buffer = RandomNumberGenerator.GetBytes(bytes);
        return Convert.ToBase64String(buffer)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>SHA-256 hex digest; used so raw secrets are never stored at rest.</summary>
    public static string Sha256(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash);
    }
}
