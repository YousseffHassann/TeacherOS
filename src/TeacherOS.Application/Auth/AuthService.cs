using System.Security.Cryptography;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Auth;

public interface IAuthService
{
    Task<RegisterResultDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct = default);

    /// <summary>Anonymous. Always succeeds outwardly (no account enumeration).</summary>
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    /// <summary>Anonymous. Accepts the email-link token or the email+code pair.</summary>
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    /// <summary>Authenticated. Revokes all refresh tokens and returns a fresh session.</summary>
    Task<AuthResponse> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
    /// <summary>Authenticated, any role. Re-checks the password, revokes all refresh tokens
    /// and returns a fresh session carrying the new email.</summary>
    Task<AuthResponse> ChangeEmailAsync(ChangeEmailRequest request, CancellationToken ct = default);

    Task<TelegramStatusDto> GetTelegramStatusAsync(CancellationToken ct = default);
    Task<TelegramLinkCodeDto> CreateTelegramLinkCodeAsync(CancellationToken ct = default);
    Task UnlinkTelegramAsync(CancellationToken ct = default);
}

public sealed class AuthService(
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<RefreshToken> refreshTokens,
    IRepository<PasswordResetToken> resetTokens,
    IRepository<Tenant> tenants,
    IRepository<TeacherProfile> teacherProfiles,
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    IJwtTokenService jwtTokenService,
    IPasswordHasherService passwordHasher,
    IClock clock,
    ICurrentUser currentUser,
    IEmailSender emailSender,
    ITelegramSender telegramSender,
    IOptions<AppOptions> appOptions,
    IValidator<RegisterRequest> registerValidator,
    IValidator<LoginRequest> loginValidator,
    IValidator<ForgotPasswordRequest> forgotValidator,
    IValidator<ResetPasswordRequest> resetValidator,
    IValidator<ChangePasswordRequest> changeValidator,
    IValidator<ChangeEmailRequest> changeEmailValidator,
    ILogger<AuthService> logger) : IAuthService
{
    private const int RefreshTokenDays = 14;
    private const int ResetTokenMinutes = 30;
    private const int MaxCodeAttempts = 5;
    private const int TelegramLinkMinutes = 30;

    /// <summary>
    /// Onboards a new tenant: creates the tenant (Pending), its owner user
    /// (CenterAdmin + Teacher, inactive) and the teacher profile. The owner can
    /// sign in only after a platform admin approves the center.
    /// </summary>
    public async Task<RegisterResultDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        await registerValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var emailTaken = await users.Query().AnyAsync(u => u.Email == email, ct);
        if (emailTaken)
            throw new ConflictException(ValidationMessages.L("An account with this email already exists.", "يوجد حساب بهذا البريد الإلكتروني بالفعل."));

        var tenant = new Tenant
        {
            Name = request.TenantName.Trim(),
            NameAr = request.TenantNameAr.Trim(),
            Slug = await CreateUniqueSlugAsync(request.TenantName, ct),
            Type = TenantType.SoloTeacher,
            ApprovalStatus = TenantApprovalStatus.Pending
        };
        await tenants.AddAsync(tenant, ct);

        var user = new User
        {
            TenantId = tenant.Id,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            FirstNameAr = request.FirstNameAr.Trim(),
            LastNameAr = request.LastNameAr.Trim(),
            Email = email,
            PasswordHash = passwordHasher.Hash(request.Password),
            IsActive = false // activated on approval
        };
        await users.AddAsync(user, ct);

        var ownerRoles = await roles.Query()
            .Where(r => r.Name == RoleNames.CenterAdmin || r.Name == RoleNames.Teacher)
            .ToListAsync(ct);
        foreach (var role in ownerRoles)
            await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = role.Id }, ct);

        await teacherProfiles.AddAsync(new TeacherProfile { TenantId = tenant.Id, UserId = user.Id }, ct);

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Center '{Center}' registered by {Email}; awaiting approval", tenant.Name, email);
        return new RegisterResultDto(PendingApproval: true);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        await loginValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await users.Query().FirstOrDefaultAsync(u => u.Email == email, ct);

        // Same failure for unknown email and wrong password: no account enumeration.
        if (user is null || !passwordHasher.Verify(user.PasswordHash, request.Password))
        {
            // Security audit trail: failed attempts are logged, never surfaced to callers.
            logger.LogWarning("Login failed for {Email}", email);
            throw new AuthenticationFailedException(ValidationMessages.L("Invalid email or password.", "البريد الإلكتروني أو كلمة المرور غير صحيحة."));
        }

        if (!user.IsActive)
        {
            // The password was correct, so telling this caller *why* leaks nothing.
            // No tenant context on an anonymous login, so the student lookup must bypass
            // the tenant filter to see the pending signup row.
            var pendingSignup = await students.Query().IgnoreQueryFilters()
                .AnyAsync(s => s.UserId == user.Id && !s.IsDeleted
                    && s.RegistrationStatus == StudentRegistrationStatus.Pending, ct);
            var pendingApproval = !pendingSignup && user.TenantId is { } tenantId && await tenants.Query()
                .AnyAsync(t => t.Id == tenantId && t.ApprovalStatus == TenantApprovalStatus.Pending, ct);
            logger.LogWarning("Login blocked for inactive user {UserId} (pending center: {Pending}, pending signup: {PendingSignup})",
                user.Id, pendingApproval, pendingSignup);
            if (pendingSignup)
                throw new AuthenticationFailedException(ValidationMessages.L(
                    "Your signup is awaiting your teacher's approval.",
                    "طلب تسجيلك في انتظار موافقة معلمك."));
            throw new AuthenticationFailedException(pendingApproval
                ? ValidationMessages.L(
                    "Your center is awaiting approval by the system administrator.",
                    "سنترك في انتظار موافقة مسؤول النظام.")
                : ValidationMessages.L("Account is no longer active.", "لم يعد هذا الحساب نشطًا."));
        }

        // A platform admin can suspend a whole center; its users keep User.IsActive=true but
        // must not be able to sign in while the tenant is deactivated.
        if (user.TenantId is { } activeTenantId
            && await tenants.Query().AnyAsync(t => t.Id == activeTenantId && !t.IsActive, ct))
        {
            logger.LogWarning("Login blocked for user {UserId}: tenant {TenantId} is deactivated", user.Id, activeTenantId);
            throw new AuthenticationFailedException(ValidationMessages.L(
                "Your center has been deactivated. Please contact the administrator.",
                "تم إيقاف تنشيط سنترك. يرجى التواصل مع مسؤول النظام."));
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
            throw new AuthenticationFailedException(ValidationMessages.L("Refresh token is invalid or expired.", "رمز التحديث غير صالح أو منتهي الصلاحية."));
        }

        var user = await users.Query().FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive)
            throw new AuthenticationFailedException(ValidationMessages.L("Account is no longer active.", "لم يعد هذا الحساب نشطًا."));

        if (user.TenantId is { } activeTenantId
            && await tenants.Query().AnyAsync(t => t.Id == activeTenantId && !t.IsActive, ct))
            throw new AuthenticationFailedException(ValidationMessages.L(
                "Your center has been deactivated. Please contact the administrator.",
                "تم إيقاف تنشيط سنترك. يرجى التواصل مع مسؤول النظام."));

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

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        await forgotValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await users.Query().FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !user.IsActive)
        {
            // Outwardly identical to success — no account enumeration; audit trail only.
            logger.LogWarning("Password reset requested for unknown or inactive email {Email}", email);
            return;
        }

        // One live request per user: a new request supersedes older ones.
        var pending = await resetTokens.Query()
            .Where(t => t.UserId == user.Id && t.UsedAtUtc == null)
            .ToListAsync(ct);
        foreach (var previous in pending)
            previous.UsedAtUtc = clock.UtcNow;

        var rawToken = TokenGenerator.CreateUrlSafeToken(32);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        await resetTokens.AddAsync(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = TokenGenerator.Sha256(rawToken),
            CodeHash = TokenGenerator.Sha256(code),
            CreatedAtUtc = clock.UtcNow,
            ExpiresAtUtc = clock.UtcNow.AddMinutes(ResetTokenMinutes)
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);

        var link = $"{appOptions.Value.PublicWebUrl.TrimEnd('/')}/reset-password?token={rawToken}";
        var delivered = false;

        if (emailSender.IsConfigured)
        {
            delivered |= await emailSender.SendAsync(
                user.Email,
                "Muthabr password reset / إعادة تعيين كلمة المرور في مثابر",
                $"""
                 Hello {user.FullName},

                 Use this link to reset your Muthabr password (valid for {ResetTokenMinutes} minutes):
                 {link}

                 Or enter this code on the reset page: {code}

                 If you did not request this, you can safely ignore this message.

                 -----

                 مرحبًا {user.FullName}،

                 لإعادة تعيين كلمة المرور استخدم هذا الرابط (صالح لمدة {ResetTokenMinutes} دقيقة):
                 {link}

                 أو أدخل هذا الرمز في صفحة إعادة التعيين: {code}

                 إذا لم تطلب ذلك، تجاهل هذه الرسالة.
                 """,
                ct);
        }

        if (user.TelegramChatId is { } chatId && telegramSender.IsConfigured)
        {
            delivered |= await telegramSender.SendAsync(chatId,
                $"Muthabr password reset code / رمز إعادة تعيين كلمة المرور في مثابر:\n\n{code}\n\n" +
                $"Valid for {ResetTokenMinutes} minutes. If you did not request this, ignore it.\n" +
                $"صالح لمدة {ResetTokenMinutes} دقيقة. إذا لم تطلب ذلك، تجاهل الرسالة.",
                ct);
        }

        if (!delivered)
        {
            // Self-hosted dev fallback: nothing was configured or every channel failed,
            // so surface the secrets in the server log — the operator is the only reader.
            logger.LogWarning(
                "Password reset for {Email} could not be delivered (no SMTP/Telegram). Link: {Link} Code: {Code}",
                user.Email, link, code);
        }
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        await resetValidator.ValidateAndThrowAsync(request, ct);

        PasswordResetToken? stored;
        if (!string.IsNullOrWhiteSpace(request.Token))
        {
            var tokenHash = TokenGenerator.Sha256(request.Token.Trim());
            stored = await resetTokens.Query().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);
        }
        else
        {
            var email = request.Email!.Trim().ToLowerInvariant();
            var owner = await users.Query().FirstOrDefaultAsync(u => u.Email == email, ct);
            stored = owner is null
                ? null
                : await resetTokens.Query()
                    .Where(t => t.UserId == owner.Id && t.UsedAtUtc == null)
                    .OrderByDescending(t => t.CreatedAtUtc)
                    .FirstOrDefaultAsync(ct);

            if (stored is not null && stored.CodeHash != TokenGenerator.Sha256(request.Code!.Trim()))
            {
                // Wrong code: 6 digits are guessable, so count attempts and burn the
                // request after too many — the rate limiter alone is not enough.
                if (++stored.FailedCodeAttempts >= MaxCodeAttempts)
                    stored.UsedAtUtc = clock.UtcNow;
                await unitOfWork.SaveChangesAsync(ct);
                stored = null;
            }
        }

        if (stored is null || stored.UsedAtUtc is not null || clock.UtcNow >= stored.ExpiresAtUtc)
            throw new AuthenticationFailedException(ValidationMessages.L(
                "The reset link or code is invalid or has expired.",
                "رابط أو رمز إعادة التعيين غير صالح أو منتهي الصلاحية."));

        var user = await users.Query().FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive)
            throw new AuthenticationFailedException(ValidationMessages.L(
                "Account is no longer active.", "لم يعد هذا الحساب نشطًا."));

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;
        stored.UsedAtUtc = clock.UtcNow;
        await RevokeActiveRefreshTokensAsync(user.Id, ct);
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Password reset completed for user {UserId}", user.Id);
    }

    public async Task<AuthResponse> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        await changeValidator.ValidateAndThrowAsync(request, ct);

        var user = await users.Query().FirstAsync(u => u.Id == userId, ct);
        if (!passwordHasher.Verify(user.PasswordHash, request.CurrentPassword))
            throw new AuthenticationFailedException(ValidationMessages.L(
                "Current password is incorrect.", "كلمة المرور الحالية غير صحيحة."));

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;

        // Every other device is signed out; this session continues on fresh tokens.
        await RevokeActiveRefreshTokensAsync(userId, ct);
        var roleNames = await GetRoleNamesAsync(userId, ct);
        var response = await IssueTokensAsync(user, roleNames, ct);
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Password changed for user {UserId}", userId);
        return response;
    }

    public async Task<AuthResponse> ChangeEmailAsync(ChangeEmailRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        await changeEmailValidator.ValidateAndThrowAsync(request, ct);

        var user = await users.Query().FirstAsync(u => u.Id == userId, ct);
        // The email is the login identity: without this check, anyone at an unattended
        // signed-in device could move the account to an address they control.
        if (!passwordHasher.Verify(user.PasswordHash, request.CurrentPassword))
            throw new AuthenticationFailedException(ValidationMessages.L(
                "Current password is incorrect.", "كلمة المرور الحالية غير صحيحة."));

        var email = request.NewEmail.Trim().ToLowerInvariant();
        var previousEmail = user.Email;
        if (email == previousEmail)
            throw new ConflictException(ValidationMessages.L(
                "This is already your email address.", "هذا هو بريدك الإلكتروني الحالي بالفعل."));

        // Soft-deleted users keep their email (unique index), so look past the filter — a
        // clear 409 beats a database error at save time.
        var emailTaken = await users.Query().IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct);
        if (emailTaken)
            throw new ConflictException(ValidationMessages.L("An account with this email already exists.", "يوجد حساب بهذا البريد الإلكتروني بالفعل."));

        user.Email = email;

        // A reset link or code already sitting in the old mailbox must die with the address.
        var pendingResets = await resetTokens.Query()
            .Where(t => t.UserId == userId && t.UsedAtUtc == null)
            .ToListAsync(ct);
        foreach (var pending in pendingResets)
            pending.UsedAtUtc = clock.UtcNow;

        // Same as a password change: every other device is signed out, and this session
        // continues on fresh tokens (the access token carries the email as a claim).
        await RevokeActiveRefreshTokensAsync(userId, ct);
        var roleNames = await GetRoleNamesAsync(userId, ct);
        var response = await IssueTokensAsync(user, roleNames, ct);
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Email changed for user {UserId}: {PreviousEmail} -> {Email}", userId, previousEmail, email);
        return response;
    }

    public async Task<TelegramStatusDto> GetTelegramStatusAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var linked = await users.Query().AnyAsync(u => u.Id == userId && u.TelegramChatId != null, ct);
        var botUsername = telegramSender.IsConfigured ? await telegramSender.GetBotUsernameAsync(ct) : null;
        return new TelegramStatusDto(telegramSender.IsConfigured, linked, botUsername);
    }

    public async Task<TelegramLinkCodeDto> CreateTelegramLinkCodeAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var botUsername = telegramSender.IsConfigured ? await telegramSender.GetBotUsernameAsync(ct) : null;
        if (botUsername is null)
            throw new ConflictException(ValidationMessages.L(
                "The Telegram bot is not configured.", "لم يتم إعداد بوت تيليجرام."));

        var user = await users.Query().FirstAsync(u => u.Id == userId, ct);
        var code = TokenGenerator.CreateUrlSafeToken(9);
        user.TelegramLinkCode = code;
        user.TelegramLinkCodeExpiresAtUtc = clock.UtcNow.AddMinutes(TelegramLinkMinutes);
        await unitOfWork.SaveChangesAsync(ct);

        return new TelegramLinkCodeDto(code, $"https://t.me/{botUsername}?start={code}", TelegramLinkMinutes);
    }

    public async Task UnlinkTelegramAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var user = await users.Query().FirstAsync(u => u.Id == userId, ct);
        user.TelegramChatId = null;
        user.TelegramLinkCode = null;
        user.TelegramLinkCodeExpiresAtUtc = null;
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task RevokeActiveRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var active = await refreshTokens.Query()
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in active)
            token.RevokedAtUtc = clock.UtcNow;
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

        var summary = new UserSummaryDto(user.Id, user.FullName, user.FullNameAr, user.Email, roleNames, user.TenantId, user.MustChangePassword);
        return new AuthResponse(access.Token, rawRefreshToken, access.ExpiresInSeconds, summary);
    }

    private async Task<string[]> GetRoleNamesAsync(Guid userId, CancellationToken ct) =>
        await userRoles.Query()
            .Where(ur => ur.UserId == userId)
            .Join(roles.Query(), ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
            .ToArrayAsync(ct);

    private async Task<string> CreateUniqueSlugAsync(string name, CancellationToken ct)
    {
        // ASCII-only: the slug becomes the students' email domain, so non-Latin
        // letters (e.g. an Arabic name) must not leak into it.
        var baseSlug = new string(name.Trim().ToLowerInvariant()
                .Select(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '-')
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
