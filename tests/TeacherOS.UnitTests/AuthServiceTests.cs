using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Auth;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Auth;
using Xunit;

namespace TeacherOS.UnitTests;

public class AuthServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _currentUser = new() { UserId = null };
    private readonly FakeEmailSender _email = new();
    private readonly FakeTelegramSender _telegram = new();
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { BypassTenantScope = true });
        foreach (var role in RoleNames.All)
            _db.Context.Roles.Add(new Role { Name = role });
        _db.Context.SaveChanges();

        _service = new AuthService(
            _db.Repo<User>(), _db.Repo<Role>(), _db.Repo<UserRole>(), _db.Repo<RefreshToken>(),
            _db.Repo<PasswordResetToken>(), _db.Repo<Tenant>(), _db.Repo<TeacherProfile>(),
            _db.Repo<TeacherOS.Domain.Students.Student>(), _db.UnitOfWork,
            new FakeJwtTokenService(), new PasswordHasherService(), _clock, _currentUser,
            _email, _telegram, Microsoft.Extensions.Options.Options.Create(new AppOptions()),
            new RegisterRequestValidator(), new LoginRequestValidator(),
            new ForgotPasswordRequestValidator(), new ResetPasswordRequestValidator(),
            new ChangePasswordRequestValidator(), new ChangeEmailRequestValidator(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);
    }

    private static RegisterRequest NewRegistration(string email = "teacher@example.com") =>
        new("Youssef", "Hassan", "يوسف", "حسن", email, "StrongPass123", "Physics Academy", "أكاديمية الفيزياء");

    /// <summary>Registers and simulates platform-admin approval (the default happy path).</summary>
    private async Task<AuthResponse> RegisterApprovedAsync(string email = "teacher@example.com")
    {
        await _service.RegisterAsync(NewRegistration(email));
        await ApproveAllTenantsAsync();
        return await _service.LoginAsync(new LoginRequest(email, "StrongPass123"));
    }

    private async Task ApproveAllTenantsAsync()
    {
        foreach (var tenant in _db.Context.Tenants)
            tenant.ApprovalStatus = TenantApprovalStatus.Approved;
        foreach (var user in _db.Context.Users)
            user.IsActive = true;
        await _db.Context.SaveChangesAsync();
    }

    [Fact]
    public async Task Register_CreatesPendingTenantWithInactiveOwner()
    {
        var result = await _service.RegisterAsync(NewRegistration());

        Assert.True(result.PendingApproval);
        var tenant = await _db.Context.Tenants.SingleAsync();
        Assert.Equal(TenantApprovalStatus.Pending, tenant.ApprovalStatus);
        var user = await _db.Context.Users.SingleAsync();
        Assert.False(user.IsActive); // cannot sign in before approval
        Assert.NotEqual("StrongPass123", user.PasswordHash); // never stored in plain text
        Assert.Equal(1, await _db.Context.TeacherProfiles.CountAsync());
        Assert.Equal(2, await _db.Context.UserRoles.CountAsync()); // CenterAdmin + Teacher
    }

    [Fact]
    public async Task Register_DuplicateEmail_Throws()
    {
        await _service.RegisterAsync(NewRegistration());
        await Assert.ThrowsAsync<ConflictException>(() => _service.RegisterAsync(NewRegistration()));
    }

    [Fact]
    public async Task Login_BeforeApproval_ExplainsPending_AfterApproval_Succeeds()
    {
        await _service.RegisterAsync(NewRegistration());

        // Correct password + pending tenant → the "awaiting approval" message.
        var blocked = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "StrongPass123")));
        Assert.Contains("approval", blocked.Message, StringComparison.OrdinalIgnoreCase);

        // Wrong password stays generic even while pending (no enumeration).
        var wrongPassword = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "WrongPass123")));
        Assert.DoesNotContain("approval", wrongPassword.Message, StringComparison.OrdinalIgnoreCase);

        await ApproveAllTenantsAsync();
        var login = await _service.LoginAsync(new LoginRequest("teacher@example.com", "StrongPass123"));
        Assert.Equal("Youssef Hassan", login.User.FullName);
        Assert.Equal("يوسف حسن", login.User.FullNameAr); // Arabic name flows through for language-aware display
    }

    [Fact]
    public async Task Login_WithWrongPassword_FailsWithoutRevealingWhichPartWasWrong()
    {
        await RegisterApprovedAsync();

        var wrongPassword = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "WrongPass123")));
        var unknownEmail = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("nobody@example.com", "StrongPass123")));

        Assert.Equal(wrongPassword.Message, unknownEmail.Message);
    }

    [Fact]
    public async Task Refresh_RotatesToken_AndOldTokenIsRejected()
    {
        var login = await RegisterApprovedAsync();

        var refreshed = await _service.RefreshAsync(new RefreshRequest(login.RefreshToken));
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);

        // The consumed token was revoked by rotation.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(login.RefreshToken)));

        // The rotated token still works.
        var again = await _service.RefreshAsync(new RefreshRequest(refreshed.RefreshToken));
        Assert.NotEmpty(again.AccessToken);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_IsRejected()
    {
        var login = await RegisterApprovedAsync();

        _clock.UtcNow = _clock.UtcNow.AddDays(15); // beyond the 14-day refresh window
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(login.RefreshToken)));
    }

    [Fact]
    public async Task ForgotThenReset_WithEmailedToken_ChangesPassword()
    {
        await RegisterApprovedAsync();

        await _service.ForgotPasswordAsync(new ForgotPasswordRequest("teacher@example.com"));
        var body = Assert.Single(_email.Sent).Body;
        var token = System.Text.RegularExpressions.Regex.Match(body, @"\?token=([\w-]+)").Groups[1].Value;

        await _service.ResetPasswordAsync(new ResetPasswordRequest(token, null, null, "NewStrong123"));

        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "StrongPass123")));
        var login = await _service.LoginAsync(new LoginRequest("teacher@example.com", "NewStrong123"));
        Assert.NotEmpty(login.AccessToken);

        // Single-use: replaying the same token must fail.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.ResetPasswordAsync(new ResetPasswordRequest(token, null, null, "Another123")));
    }

    [Fact]
    public async Task Reset_WithEmailedCode_Works_AndWrongCodesBurnTheRequest()
    {
        await RegisterApprovedAsync();
        await _service.ForgotPasswordAsync(new ForgotPasswordRequest("teacher@example.com"));
        var body = Assert.Single(_email.Sent).Body;
        var code = System.Text.RegularExpressions.Regex.Match(body, @"\b(\d{6})\b").Groups[1].Value;

        // Wrong guesses count; the 5th burns the request even if the right code follows.
        for (var attempt = 0; attempt < 5; attempt++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.ResetPasswordAsync(
                new ResetPasswordRequest(null, "teacher@example.com", "000000", "NewStrong123")));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.ResetPasswordAsync(
            new ResetPasswordRequest(null, "teacher@example.com", code, "NewStrong123")));

        // A fresh request with the correct code succeeds.
        await _service.ForgotPasswordAsync(new ForgotPasswordRequest("teacher@example.com"));
        var freshCode = System.Text.RegularExpressions.Regex.Match(
            _email.Sent[^1].Body, @"\b(\d{6})\b").Groups[1].Value;
        await _service.ResetPasswordAsync(
            new ResetPasswordRequest(null, "teacher@example.com", freshCode, "NewStrong123"));
        var login = await _service.LoginAsync(new LoginRequest("teacher@example.com", "NewStrong123"));
        Assert.NotEmpty(login.AccessToken);
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_DoesNotSendOrThrow()
    {
        await _service.ForgotPasswordAsync(new ForgotPasswordRequest("nobody@example.com"));
        Assert.Empty(_email.Sent);
    }

    [Fact]
    public async Task ChangePassword_VerifiesCurrent_RevokesOtherSessions()
    {
        var login = await RegisterApprovedAsync();
        _currentUser.UserId = login.User.Id;

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.ChangePasswordAsync(
            new ChangePasswordRequest("WrongCurrent1", "NewStrong123")));

        var response = await _service.ChangePasswordAsync(
            new ChangePasswordRequest("StrongPass123", "NewStrong123"));
        Assert.NotEmpty(response.RefreshToken);

        // The pre-change refresh token was revoked; the fresh one still works.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(login.RefreshToken)));
        var refreshed = await _service.RefreshAsync(new RefreshRequest(response.RefreshToken));
        Assert.NotEmpty(refreshed.AccessToken);
    }

    [Fact]
    public async Task ChangeEmail_VerifiesPassword_MovesTheLogin_RevokesOtherSessions()
    {
        var login = await RegisterApprovedAsync();
        _currentUser.UserId = login.User.Id;

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.ChangeEmailAsync(
            new ChangeEmailRequest("new@example.com", "WrongCurrent1")));
        Assert.Equal("teacher@example.com", (await _db.Context.Users.SingleAsync()).Email);

        // Stored normalised, exactly like registration and login.
        var response = await _service.ChangeEmailAsync(
            new ChangeEmailRequest("  New@Example.com ", "StrongPass123"));
        Assert.Equal("new@example.com", response.User.Email);

        // The old address no longer signs in; the new one does, with the same password.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "StrongPass123")));
        var relogin = await _service.LoginAsync(new LoginRequest("new@example.com", "StrongPass123"));
        Assert.Equal(login.User.Id, relogin.User.Id);

        // The pre-change refresh token was revoked; the fresh one still works.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(login.RefreshToken)));
        var refreshed = await _service.RefreshAsync(new RefreshRequest(response.RefreshToken));
        Assert.Equal("new@example.com", refreshed.User.Email);
    }

    [Fact]
    public async Task ChangeEmail_RejectsTakenOrUnchangedOrMalformedEmail()
    {
        await RegisterApprovedAsync("other@example.com");
        // A removed account still reserves its address (the unique index ignores soft delete).
        _db.Context.Users.Add(new User
        {
            FirstName = "Gone", LastName = "User", Email = "removed@example.com",
            PasswordHash = "-", IsDeleted = true
        });
        await _db.Context.SaveChangesAsync();

        var login = await RegisterApprovedAsync();
        _currentUser.UserId = login.User.Id;

        await Assert.ThrowsAsync<ConflictException>(() => _service.ChangeEmailAsync(
            new ChangeEmailRequest("OTHER@example.com", "StrongPass123")));
        await Assert.ThrowsAsync<ConflictException>(() => _service.ChangeEmailAsync(
            new ChangeEmailRequest("removed@example.com", "StrongPass123")));
        await Assert.ThrowsAsync<ConflictException>(() => _service.ChangeEmailAsync(
            new ChangeEmailRequest("teacher@example.com", "StrongPass123")));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.ChangeEmailAsync(
            new ChangeEmailRequest("not-an-email", "StrongPass123")));

        var user = await _db.Context.Users.SingleAsync(u => u.Id == login.User.Id);
        Assert.Equal("teacher@example.com", user.Email);
    }

    [Fact]
    public async Task ChangeEmail_BurnsResetLinksSentToTheOldAddress()
    {
        var login = await RegisterApprovedAsync();
        await _service.ForgotPasswordAsync(new ForgotPasswordRequest("teacher@example.com"));
        var token = System.Text.RegularExpressions.Regex.Match(
            Assert.Single(_email.Sent).Body, @"\?token=([\w-]+)").Groups[1].Value;

        _currentUser.UserId = login.User.Id;
        await _service.ChangeEmailAsync(new ChangeEmailRequest("new@example.com", "StrongPass123"));

        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.ResetPasswordAsync(new ResetPasswordRequest(token, null, null, "NewStrong123")));
        var relogin = await _service.LoginAsync(new LoginRequest("new@example.com", "StrongPass123"));
        Assert.NotEmpty(relogin.AccessToken);
    }

    public void Dispose() => _db.Dispose();
}
