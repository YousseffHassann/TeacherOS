using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Application.Auth;

public sealed record AssistantAccountDto(
    Guid Id,
    string FirstName,
    string LastName,
    string? FirstNameAr,
    string? LastNameAr,
    string FullName,
    string? FullNameAr,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    bool MustChangePassword,
    DateTime? LastLoginAtUtc,
    DateTime CreatedAtUtc);

public sealed record CreateAssistantAccountRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string Email,
    string? PhoneNumber,
    string Password);

public sealed record UpdateAssistantAccountRequest(
    string FirstName,
    string LastName,
    string FirstNameAr,
    string LastNameAr,
    string? PhoneNumber);

public sealed record ResetAssistantPasswordRequest(string NewPassword);

public interface IAssistantAccountService
{
    Task<IReadOnlyList<AssistantAccountDto>> GetAllAsync(CancellationToken ct = default);
    Task<AssistantAccountDto> CreateAsync(CreateAssistantAccountRequest request, CancellationToken ct = default);
    Task<AssistantAccountDto> UpdateAsync(Guid id, UpdateAssistantAccountRequest request, CancellationToken ct = default);
    /// <summary>Deactivating also revokes the assistant's refresh tokens, so the session
    /// ends when the current access token expires instead of living on for 14 days.</summary>
    Task<AssistantAccountDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    /// <summary>Owner-set temporary password; the assistant must change it on next login.</summary>
    Task<AssistantAccountDto> ResetPasswordAsync(Guid id, ResetAssistantPasswordRequest request, CancellationToken ct = default);
    Task RemoveAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Assistant accounts: helper logins the center owner hands to a secretary or co-worker.
/// An assistant is a <see cref="RoleNames.Teacher"/> plus the <see cref="RoleNames.Assistant"/>
/// marker, so it can do everything the owner does except read revenue and use this service.
/// <see cref="User"/> rows are not tenant-owned (no global filter), so every query here pins
/// <c>TenantId</c> explicitly — an id from another center is simply "not found".
/// </summary>
public sealed class AssistantAccountService(
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<RefreshToken> refreshTokens,
    IUnitOfWork unitOfWork,
    IPasswordHasherService passwordHasher,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<CreateAssistantAccountRequest> createValidator,
    IValidator<UpdateAssistantAccountRequest> updateValidator,
    IValidator<ResetAssistantPasswordRequest> resetValidator,
    ILogger<AssistantAccountService> logger) : IAssistantAccountService
{
    public async Task<IReadOnlyList<AssistantAccountDto>> GetAllAsync(CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        var rows = await AssistantsOf(tenantId)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<AssistantAccountDto> CreateAsync(CreateAssistantAccountRequest request, CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        await createValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        // Soft-deleted users keep their email (unique index), so look past the filter — a
        // clear 409 beats a database error at save time.
        var emailTaken = await users.Query().IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct);
        if (emailTaken)
            throw new ConflictException(ValidationMessages.L(
                "An account with this email already exists.", "يوجد حساب بهذا البريد الإلكتروني بالفعل."));

        var roleRows = await roles.Query()
            .Where(r => r.Name == RoleNames.Teacher || r.Name == RoleNames.Assistant)
            .ToListAsync(ct);
        if (roleRows.Count != 2)
            throw new InvalidOperationException("The Teacher and Assistant roles must be seeded before assistants can be created.");

        var user = new User
        {
            TenantId = tenantId,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            FirstNameAr = request.FirstNameAr.Trim(),
            LastNameAr = request.LastNameAr.Trim(),
            Email = email,
            PhoneNumber = NormalizePhone(request.PhoneNumber),
            PasswordHash = passwordHasher.Hash(request.Password),
            IsActive = true,
            // The owner typed this password; the assistant must pick their own on first login.
            MustChangePassword = true
        };
        await users.AddAsync(user, ct);
        foreach (var role in roleRows)
            await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = role.Id }, ct);

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Assistant account {Email} created for tenant {TenantId} by user {OwnerId}",
            email, tenantId, currentUser.UserId);
        return ToDto(user);
    }

    public async Task<AssistantAccountDto> UpdateAsync(Guid id, UpdateAssistantAccountRequest request, CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        await updateValidator.ValidateAndThrowAsync(request, ct);
        var user = await FindAsync(tenantId, id, ct);

        user.FirstName = request.FirstName.Trim();
        user.LastName = request.LastName.Trim();
        user.FirstNameAr = request.FirstNameAr.Trim();
        user.LastNameAr = request.LastNameAr.Trim();
        user.PhoneNumber = NormalizePhone(request.PhoneNumber);

        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(user);
    }

    public async Task<AssistantAccountDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        var user = await FindAsync(tenantId, id, ct);

        user.IsActive = isActive;
        if (!isActive)
            await RevokeRefreshTokensAsync(user.Id, ct);

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Assistant account {UserId} {State} by user {OwnerId}",
            user.Id, isActive ? "reactivated" : "deactivated", currentUser.UserId);
        return ToDto(user);
    }

    public async Task<AssistantAccountDto> ResetPasswordAsync(Guid id, ResetAssistantPasswordRequest request, CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        await resetValidator.ValidateAndThrowAsync(request, ct);
        var user = await FindAsync(tenantId, id, ct);

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = true;
        // Whoever held the old password is signed out everywhere.
        await RevokeRefreshTokensAsync(user.Id, ct);

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Assistant account {UserId} password reset by user {OwnerId}", user.Id, currentUser.UserId);
        return ToDto(user);
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        var tenantId = RequireOwner();
        var user = await FindAsync(tenantId, id, ct);

        user.IsActive = false;
        await RevokeRefreshTokensAsync(user.Id, ct);
        // Explicit soft delete (not Remove + interceptor): the row must survive so the unique
        // email stays reserved and the audit trail keeps the account, regardless of which
        // persistence pipeline saves it.
        user.IsDeleted = true;

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Assistant account {UserId} removed by user {OwnerId}", user.Id, currentUser.UserId);
    }

    /// <summary>
    /// Tenant context plus the owner check. The controller policy already rejects
    /// assistants, but an assistant also carries the Teacher role, so any future caller
    /// that trusts a plain role list would let it through — this is the backstop.
    /// </summary>
    private Guid RequireOwner()
    {
        var tenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        if (currentUser.IsInRole(RoleNames.Assistant))
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Assistant accounts cannot manage other assistant accounts.",
                "لا يمكن لحساب المساعد إدارة حسابات المساعدين."));
        return tenantId;
    }

    private IQueryable<User> AssistantsOf(Guid tenantId) =>
        users.Query().Where(u => u.TenantId == tenantId
            && u.UserRoles.Any(ur => ur.Role!.Name == RoleNames.Assistant));

    private async Task<User> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        await AssistantsOf(tenantId).FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NotFoundException("AssistantAccount", id);

    private async Task RevokeRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var active = await refreshTokens.Query()
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in active)
            token.RevokedAtUtc = clock.UtcNow;
    }

    private static string? NormalizePhone(string? phone) =>
        string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();

    private static AssistantAccountDto ToDto(User u) => new(
        u.Id, u.FirstName, u.LastName, u.FirstNameAr, u.LastNameAr,
        u.FullName, string.IsNullOrEmpty(u.FullNameAr) ? null : u.FullNameAr,
        u.Email, u.PhoneNumber, u.IsActive, u.MustChangePassword, u.LastLoginAtUtc, u.CreatedAtUtc);
}
