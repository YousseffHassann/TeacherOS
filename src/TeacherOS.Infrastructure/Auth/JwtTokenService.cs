using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public required string Issuer { get; set; }
    public required string Audience { get; set; }
    /// <summary>Symmetric signing key; at least 32 bytes. Keep in user-secrets/env in production.</summary>
    public required string SigningKey { get; set; }
    public int AccessTokenMinutes { get; set; } = 60;
}

/// <summary>Custom claim names used across API and SPA. Inbound claim mapping is disabled.</summary>
public static class AppClaimTypes
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string FullName = "name";
    public const string TenantId = "tenant_id";
    public const string Role = "role";
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, IClock clock) : IJwtTokenService
{
    private readonly JwtOptions _options = options.Value;

    public AccessTokenResult CreateAccessToken(User user, IReadOnlyCollection<string> roles)
    {
        var now = clock.UtcNow;
        var expires = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(AppClaimTypes.UserId, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(AppClaimTypes.Email, user.Email),
            new(AppClaimTypes.FullName, user.FullName)
        };
        if (user.TenantId is { } tenantId)
            claims.Add(new Claim(AppClaimTypes.TenantId, tenantId.ToString()));
        claims.AddRange(roles.Select(r => new Claim(AppClaimTypes.Role, r)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now,
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        var encoded = new JwtSecurityTokenHandler().WriteToken(token);
        return new AccessTokenResult(encoded, (int)(expires - now).TotalSeconds);
    }
}
