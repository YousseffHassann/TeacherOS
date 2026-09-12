using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Security;

namespace TeacherOS.Infrastructure.Storage;

/// <summary>
/// Short-lived streaming tokens: HMAC-SHA256 over "resourceId|userId|expiryTicks" with a
/// key derived from the JWT signing key (purpose-bound derivation, so a stream token can
/// never be replayed as anything else). Constant-time comparison prevents timing attacks.
/// </summary>
public sealed class HmacStreamTokenService : IStreamTokenService
{
    private readonly byte[] _key;
    private readonly IClock _clock;

    public HmacStreamTokenService(IOptions<JwtOptions> jwtOptions, IClock clock)
    {
        _clock = clock;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(jwtOptions.Value.SigningKey));
        _key = hmac.ComputeHash("teacheros:stream-token:v1"u8.ToArray());
    }

    public string Issue(Guid resourceId, Guid userId, TimeSpan lifetime) =>
        IssueUntil(resourceId, userId, _clock.UtcNow.Add(lifetime));

    public string IssueUntil(Guid resourceId, Guid userId, DateTime expiresUtc)
    {
        var payload = $"{resourceId:N}|{userId:N}|{expiresUtc.Ticks}";
        return $"{Base64Url.EncodeString(payload)}.{Base64Url.Encode(Sign(payload))}";
    }

    public StreamTokenValidation Validate(string token, Guid resourceId)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
            return new StreamTokenValidation(false, null, "Malformed stream token.");

        string payload;
        byte[] signature;
        try
        {
            payload = Encoding.UTF8.GetString(Base64Url.Decode(parts[0]));
            signature = Base64Url.Decode(parts[1]);
        }
        catch (FormatException)
        {
            return new StreamTokenValidation(false, null, "Malformed stream token.");
        }

        if (!CryptographicOperations.FixedTimeEquals(Sign(payload), signature))
            return new StreamTokenValidation(false, null, "Stream token signature is invalid.");

        var fields = payload.Split('|');
        if (fields.Length != 3 ||
            !Guid.TryParseExact(fields[0], "N", out var tokenResourceId) ||
            !Guid.TryParseExact(fields[1], "N", out var userId) ||
            !long.TryParse(fields[2], out var expiresTicks))
            return new StreamTokenValidation(false, null, "Malformed stream token.");

        if (tokenResourceId != resourceId)
            return new StreamTokenValidation(false, null, "Stream token was issued for a different resource.");
        if (_clock.UtcNow.Ticks >= expiresTicks)
            return new StreamTokenValidation(false, null, "Stream token has expired. Request a new playback grant.");

        return new StreamTokenValidation(true, userId, null);
    }

    private byte[] Sign(string payload)
    {
        using var hmac = new HMACSHA256(_key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
    }
}
