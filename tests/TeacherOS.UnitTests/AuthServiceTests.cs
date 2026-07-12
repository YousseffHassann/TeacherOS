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
            _db.Repo<PasswordResetToken>(), _db.Repo<Tenant>(), _db.Repo<TeacherProfile>(), _db.UnitOfWork,
            new FakeJwtTokenService(), new PasswordHasherService(), _clock, _currentUser,
            _email, _telegram, Microsoft.Extensions.Options.Options.Create(new AppOptions()),
            new RegisterRequestValidator(), new LoginRequestValidator(),
            new ForgotPasswordRequestValidator(), new ResetPasswordRequestValidator(),
            new ChangePasswordRequestValidator(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);
    }

    private static RegisterRequest NewRegistration(string email = "teacher@example.com") =>
        new("Youssef", "Hassan", email, "StrongPass123", "Physics Academy");

    [Fact]
    public async Task Register_CreatesTenantUserRolesAndProfile()
    {
        var response = await _service.RegisterAsync(NewRegistration());

        Assert.Contains(RoleNames.Teacher, response.User.Roles);
        Assert.Contains(RoleNames.CenterAdmin, response.User.Roles);
        Assert.NotNull(response.User.TenantId);
        Assert.NotEmpty(response.RefreshToken);

        Assert.Equal(1, await _db.Context.Tenants.CountAsync());
        Assert.Equal(1, await _db.Context.TeacherProfiles.CountAsync());
        var user = await _db.Context.Users.SingleAsync();
        Assert.NotEqual("StrongPass123", user.PasswordHash); // never stored in plain text
    }

    [Fact]
    public async Task Register_DuplicateEmail_Throws()
    {
        await _service.RegisterAsync(NewRegistration());
        await Assert.ThrowsAsync<ConflictException>(() => _service.RegisterAsync(NewRegistration()));
    }

    [Fact]
    public async Task Login_WithCorrectPassword_Succeeds()
    {
        await _service.RegisterAsync(NewRegistration());

        var response = await _service.LoginAsync(new LoginRequest("teacher@example.com", "StrongPass123"));

        Assert.Equal("Youssef Hassan", response.User.FullName);
    }

    [Fact]
    public async Task Login_WithWrongPassword_FailsWithoutRevealingWhichPartWasWrong()
    {
        await _service.RegisterAsync(NewRegistration());

        var wrongPassword = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("teacher@example.com", "WrongPass123")));
        var unknownEmail = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.LoginAsync(new LoginRequest("nobody@example.com", "StrongPass123")));

        Assert.Equal(wrongPassword.Message, unknownEmail.Message);
    }

    [Fact]
    public async Task Refresh_RotatesToken_AndOldTokenIsRejected()
    {
        var login = await _service.RegisterAsync(NewRegistration());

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
        var login = await _service.RegisterAsync(NewRegistration());

        _clock.UtcNow = _clock.UtcNow.AddDays(15); // beyond the 14-day refresh window
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(login.RefreshToken)));
    }

    [Fact]
    public async Task ForgotThenReset_WithEmailedToken_ChangesPassword()
    {
        await _service.RegisterAsync(NewRegistration());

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
        await _service.RegisterAsync(NewRegistration());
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
        var registered = await _service.RegisterAsync(NewRegistration());
        _currentUser.UserId = registered.User.Id;

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.ChangePasswordAsync(
            new ChangePasswordRequest("WrongCurrent1", "NewStrong123")));

        var response = await _service.ChangePasswordAsync(
            new ChangePasswordRequest("StrongPass123", "NewStrong123"));
        Assert.NotEmpty(response.RefreshToken);

        // The pre-change refresh token was revoked; the fresh one still works.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _service.RefreshAsync(new RefreshRequest(registered.RefreshToken)));
        var refreshed = await _service.RefreshAsync(new RefreshRequest(response.RefreshToken));
        Assert.NotEmpty(refreshed.AccessToken);
    }

    public void Dispose() => _db.Dispose();
}
