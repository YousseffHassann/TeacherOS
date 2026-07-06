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
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { BypassTenantScope = true });
        foreach (var role in RoleNames.All)
            _db.Context.Roles.Add(new Role { Name = role });
        _db.Context.SaveChanges();

        _service = new AuthService(
            _db.Repo<User>(), _db.Repo<Role>(), _db.Repo<UserRole>(), _db.Repo<RefreshToken>(),
            _db.Repo<Tenant>(), _db.Repo<TeacherProfile>(), _db.UnitOfWork,
            new FakeJwtTokenService(), new PasswordHasherService(), _clock,
            new RegisterRequestValidator(), new LoginRequestValidator(),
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

    public void Dispose() => _db.Dispose();
}
