using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Auth;

public interface IAuthService
{
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct = default);
}

public sealed class AuthService(
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<RefreshToken> refreshTokens,
    IRepository<Tenant> tenants,
    IRepository<TeacherProfile> teacherProfiles,
    IUnitOfWork unitOfWork,
    IJwtTokenService jwtTokenService,
    IPasswordHasherService passwordHasher,
    IClock clock,
    IValidator<RegisterRequest> registerValidator,
    IValidator<LoginRequest> loginValidator,
    ILogger<AuthService> logger) : IAuthService
{
    private const int RefreshTokenDays = 14;

    /// <summary>
    /// Onboards a new tenant: creates the tenant, its owner user (CenterAdmin + Teacher)
    /// and the teacher profile, then signs the user in.
    /// </summary>
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        await registerValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var emailTaken = await users.Query().AnyAsync(u => u.Email == email, ct);
        if (emailTaken)
            throw new ConflictException("An account with this email already exists.");

        var tenant = new Tenant
        {
            Name = request.TenantName.Trim(),
            Slug = await CreateUniqueSlugAsync(request.TenantName, ct),
            Type = TenantType.SoloTeacher
        };
        await tenants.AddAsync(tenant, ct);

        var user = new User
        {
            TenantId = tenant.Id,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Email = email,
            PasswordHash = passwordHasher.Hash(request.Password)
        };
        await users.AddAsync(user, ct);

        var ownerRoles = await roles.Query()
            .Where(r => r.Name == RoleNames.CenterAdmin || r.Name == RoleNames.Teacher)
            .ToListAsync(ct);
        foreach (var role in ownerRoles)
            await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = role.Id }, ct);

        await teacherProfiles.AddAsync(new TeacherProfile { TenantId = tenant.Id, UserId = user.Id }, ct);

        var response = await IssueTokensAsync(user, ownerRoles.Select(r => r.Name).ToArray(), ct);
        await unitOfWork.SaveChangesAsync(ct);
        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        await loginValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await users.Query().FirstOrDefaultAsync(u => u.Email == email, ct);

        // Same failure for unknown email and wrong password: no account enumeration.
        if (user is null || !user.IsActive || !passwordHasher.Verify(user.PasswordHash, request.Password))
        {
            // Security audit trail: failed attempts are logged, never surfaced to callers.
            logger.LogWarning("Login failed for {Email}", email);
            throw new AuthenticationFailedException("Invalid email or password.");
        }

        logger.LogInformation("Login succeeded for user {UserId}", user.Id);
        user.LastLoginAtUtc = clock.UtcNow;
        var roleNames = await GetRoleNamesAsync(user.Id, ct);

        var response = await IssueTokensAsync(user, roleNames, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return response;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var tokenHash = TokenGenerator.Sha256(request.RefreshToken);
        var stored = await refreshTokens.Query().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (stored is null || stored.RevokedAtUtc is not null || clock.UtcNow >= stored.ExpiresAtUtc)
        {
            // A revoked-token replay can indicate token theft — worth an audit line.
            if (stored?.RevokedAtUtc is not null)
                logger.LogWarning("Revoked refresh token replayed for user {UserId}", stored.UserId);
            throw new AuthenticationFailedException("Refresh token is invalid or expired.");
        }

        var user = await users.Query().FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive)
            throw new AuthenticationFailedException("Account is no longer active.");

        // Rotation: the presented token is revoked and a fresh one is issued.
        stored.RevokedAtUtc = clock.UtcNow;
        var roleNames = await GetRoleNamesAsync(user.Id, ct);
        var response = await IssueTokensAsync(user, roleNames, ct);
        stored.ReplacedByTokenHash = TokenGenerator.Sha256(response.RefreshToken);

        await unitOfWork.SaveChangesAsync(ct);
        return response;
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var tokenHash = TokenGenerator.Sha256(request.RefreshToken);
        var stored = await refreshTokens.Query().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);
        if (stored is { RevokedAtUtc: null })
        {
            stored.RevokedAtUtc = clock.UtcNow;
            await unitOfWork.SaveChangesAsync(ct);
        }
    }

    private async Task<AuthResponse> IssueTokensAsync(User user, IReadOnlyCollection<string> roleNames, CancellationToken ct)
    {
        var access = jwtTokenService.CreateAccessToken(user, roleNames);

        var rawRefreshToken = TokenGenerator.CreateUrlSafeToken(48);
        await refreshTokens.AddAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = TokenGenerator.Sha256(rawRefreshToken),
            CreatedAtUtc = clock.UtcNow,
            ExpiresAtUtc = clock.UtcNow.AddDays(RefreshTokenDays)
        }, ct);

        var summary = new UserSummaryDto(user.Id, user.FullName, user.Email, roleNames, user.TenantId);
        return new AuthResponse(access.Token, rawRefreshToken, access.ExpiresInSeconds, summary);
    }

    private async Task<string[]> GetRoleNamesAsync(Guid userId, CancellationToken ct) =>
        await userRoles.Query()
            .Where(ur => ur.UserId == userId)
            .Join(roles.Query(), ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
            .ToArrayAsync(ct);

    private async Task<string> CreateUniqueSlugAsync(string name, CancellationToken ct)
    {
        var baseSlug = new string(name.Trim().ToLowerInvariant()
                .Select(c => char.IsLetterOrDigit(c) ? c : '-')
                .ToArray())
            .Trim('-');
        if (string.IsNullOrEmpty(baseSlug)) baseSlug = "tenant";

        var slug = baseSlug;
        var suffix = 1;
        while (await tenants.Query().AnyAsync(t => t.Slug == slug, ct))
            slug = $"{baseSlug}-{++suffix}";
        return slug;
    }
}
