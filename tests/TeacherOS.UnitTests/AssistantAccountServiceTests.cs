using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TeacherOS.Application.Auth;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;
using Xunit;

namespace TeacherOS.UnitTests;

public class AssistantAccountServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _currentUser;
    private readonly AssistantAccountService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly PasswordHasherService _hasher = new();

    public AssistantAccountServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        foreach (var role in RoleNames.All)
            _db.Context.Roles.Add(new Role { Name = role });
        _db.Context.SaveChanges();

        // The center owner: Teacher + CenterAdmin, exactly as registration mints it.
        _currentUser = new FakeCurrentUser
        {
            TenantId = _tenantId,
            Roles = [RoleNames.Teacher, RoleNames.CenterAdmin]
        };

        _service = new AssistantAccountService(
            _db.Repo<User>(), _db.Repo<Role>(), _db.Repo<UserRole>(), _db.Repo<RefreshToken>(),
            _db.UnitOfWork, _hasher, _currentUser, _clock,
            new CreateAssistantAccountRequestValidator(), new UpdateAssistantAccountRequestValidator(),
            new ResetAssistantPasswordRequestValidator(),
            NullLogger<AssistantAccountService>.Instance);
    }

    private static CreateAssistantAccountRequest NewRequest(string email = "sara@example.com") =>
        new("Sara", "Ahmed", "سارة", "أحمد", email, " 0100 123 4567 ", "StrongPass123");

    private Guid RoleId(string name) => _db.Context.Roles.Single(r => r.Name == name).Id;

    /// <summary>Plants an assistant in another center directly, bypassing the service.</summary>
    private User AddForeignAssistant()
    {
        var user = new User
        {
            TenantId = _otherTenantId, FirstName = "Other", LastName = "Center",
            Email = "other@example.com", PasswordHash = "x"
        };
        _db.Context.Users.Add(user);
        _db.Context.UserRoles.AddRange(
            new UserRole { UserId = user.Id, RoleId = RoleId(RoleNames.Teacher) },
            new UserRole { UserId = user.Id, RoleId = RoleId(RoleNames.Assistant) });
        _db.Context.SaveChanges();
        return user;
    }

    [Fact]
    public async Task Create_MintsTeacherPlusAssistant_WithTemporaryPassword()
    {
        var dto = await _service.CreateAsync(NewRequest());

        var user = await _db.Context.Users.SingleAsync(u => u.Id == dto.Id);
        Assert.Equal(_tenantId, user.TenantId);
        Assert.Equal("sara@example.com", user.Email);        // normalised
        Assert.Equal("0100 123 4567", user.PhoneNumber);     // trimmed
        Assert.True(user.IsActive);
        Assert.True(user.MustChangePassword);                // owner-typed password is temporary
        Assert.True(_hasher.Verify(user.PasswordHash, "StrongPass123"));

        var roleNames = await _db.Context.UserRoles
            .Where(ur => ur.UserId == user.Id)
            .Join(_db.Context.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .ToListAsync();
        Assert.Equal(new[] { RoleNames.Assistant, RoleNames.Teacher }, roleNames.OrderBy(n => n));

        Assert.Equal("Sara Ahmed", dto.FullName);
        Assert.Equal("سارة أحمد", dto.FullNameAr);
    }

    [Fact]
    public async Task Create_RejectsDuplicateEmail_EvenWhenTheOtherAccountIsSoftDeleted()
    {
        var first = await _service.CreateAsync(NewRequest());
        await Assert.ThrowsAsync<ConflictException>(() => _service.CreateAsync(NewRequest()));

        await _service.RemoveAsync(first.Id);
        // Still taken: the unique index sees soft-deleted rows, so the service must too.
        await Assert.ThrowsAsync<ConflictException>(() => _service.CreateAsync(NewRequest()));
    }

    [Fact]
    public async Task Create_ValidatesNamesAndPassword()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(
            NewRequest() with { Password = "weak" }));
        await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(
            NewRequest() with { FirstNameAr = "Sara" })); // Arabic name must be Arabic
        await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(
            NewRequest() with { Email = "not-an-email" }));
    }

    [Fact]
    public async Task Assistant_CannotReadOrManageAssistants()
    {
        var existing = await _service.CreateAsync(NewRequest());

        // Now act as an assistant: Teacher role too, so a plain role list would admit it.
        _currentUser.Roles = [RoleNames.Teacher, RoleNames.Assistant];

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetAllAsync());
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.CreateAsync(NewRequest("b@example.com")));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.SetActiveAsync(existing.Id, false));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.ResetPasswordAsync(
            existing.Id, new ResetAssistantPasswordRequest("AnotherPass123")));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.RemoveAsync(existing.Id));

        Assert.Equal(1, await _db.Context.Users.CountAsync()); // nothing slipped through
    }

    [Fact]
    public async Task NoTenantContext_IsForbidden()
    {
        _currentUser.TenantId = null;
        _currentUser.Roles = [RoleNames.PlatformAdmin];
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetAllAsync());
    }

    [Fact]
    public async Task GetAll_ListsOnlyThisCentersAssistants_NotTheOwner()
    {
        // The owner's own login lives in the same tenant but carries no Assistant role.
        _db.Context.Users.Add(new User
        {
            Id = _currentUser.UserId!.Value, TenantId = _tenantId, FirstName = "Owner", LastName = "One",
            Email = "owner@example.com", PasswordHash = "x"
        });
        _db.Context.SaveChanges();
        AddForeignAssistant();
        await _service.CreateAsync(NewRequest("zed@example.com") with { FirstName = "Zed" });
        await _service.CreateAsync(NewRequest("amir@example.com") with { FirstName = "Amir" });

        var list = await _service.GetAllAsync();

        Assert.Equal(new[] { "Amir", "Zed" }, list.Select(a => a.FirstName)); // sorted by name
        Assert.DoesNotContain(list, a => a.Email == "other@example.com");
        Assert.DoesNotContain(list, a => a.Email == "owner@example.com");
    }

    [Fact]
    public async Task ForeignAssistant_IsNotFound_ForEveryMutation()
    {
        var foreign = AddForeignAssistant();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.UpdateAsync(
            foreign.Id, new UpdateAssistantAccountRequest("X", "Y", "س", "ص", null)));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.SetActiveAsync(foreign.Id, false));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.ResetPasswordAsync(
            foreign.Id, new ResetAssistantPasswordRequest("AnotherPass123")));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.RemoveAsync(foreign.Id));

        var untouched = await _db.Context.Users.SingleAsync(u => u.Id == foreign.Id);
        Assert.True(untouched.IsActive);
        Assert.Equal("x", untouched.PasswordHash);
    }

    [Fact]
    public async Task Deactivate_RevokesRefreshTokens_AndReactivateRestoresLogin()
    {
        var dto = await _service.CreateAsync(NewRequest());
        _db.Context.RefreshTokens.Add(new RefreshToken
        {
            UserId = dto.Id, TokenHash = "h1", CreatedAtUtc = _clock.UtcNow, ExpiresAtUtc = _clock.UtcNow.AddDays(14)
        });
        _db.Context.SaveChanges();

        var off = await _service.SetActiveAsync(dto.Id, false);
        Assert.False(off.IsActive);
        var token = await _db.Context.RefreshTokens.SingleAsync(t => t.UserId == dto.Id);
        Assert.Equal(_clock.UtcNow, token.RevokedAtUtc);

        var on = await _service.SetActiveAsync(dto.Id, true);
        Assert.True(on.IsActive);
    }

    [Fact]
    public async Task ResetPassword_SetsTemporaryPassword_AndSignsOutEverywhere()
    {
        var dto = await _service.CreateAsync(NewRequest());
        var user = await _db.Context.Users.SingleAsync(u => u.Id == dto.Id);
        user.MustChangePassword = false; // the assistant had already chosen their own password
        _db.Context.RefreshTokens.Add(new RefreshToken
        {
            UserId = dto.Id, TokenHash = "h2", CreatedAtUtc = _clock.UtcNow, ExpiresAtUtc = _clock.UtcNow.AddDays(14)
        });
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ValidationException>(() => _service.ResetPasswordAsync(
            dto.Id, new ResetAssistantPasswordRequest("short")));

        var reset = await _service.ResetPasswordAsync(dto.Id, new ResetAssistantPasswordRequest("FreshPass456"));

        Assert.True(reset.MustChangePassword);
        Assert.True(_hasher.Verify(user.PasswordHash, "FreshPass456"));
        var token = await _db.Context.RefreshTokens.SingleAsync(t => t.UserId == dto.Id);
        Assert.NotNull(token.RevokedAtUtc);
    }

    [Fact]
    public async Task Update_ChangesNamesAndPhone_Only()
    {
        var dto = await _service.CreateAsync(NewRequest());

        var updated = await _service.UpdateAsync(dto.Id,
            new UpdateAssistantAccountRequest("Sarah", "Ali", "سارة", "علي", "   "));

        Assert.Equal("Sarah Ali", updated.FullName);
        Assert.Equal("سارة علي", updated.FullNameAr);
        Assert.Null(updated.PhoneNumber); // blank clears it
        Assert.Equal("sara@example.com", updated.Email); // email is not editable here
    }

    [Fact]
    public async Task Remove_SoftDeletes_AndDropsFromTheList()
    {
        var dto = await _service.CreateAsync(NewRequest());

        await _service.RemoveAsync(dto.Id);

        Assert.Empty(await _service.GetAllAsync());
        var row = await _db.Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == dto.Id);
        Assert.True(row.IsDeleted);
        Assert.False(row.IsActive);
        await Assert.ThrowsAsync<NotFoundException>(() => _service.RemoveAsync(dto.Id)); // gone for good
    }

    public void Dispose() => _db.Dispose();
}
