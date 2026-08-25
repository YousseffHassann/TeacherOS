using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Tenancy;

public sealed record TenantAdminListItemDto(
    Guid Id, string Name, TenantApprovalStatus ApprovalStatus, bool IsActive, DateTime CreatedAtUtc,
    DateTime? ApprovedAtUtc, string? OwnerName, string? OwnerEmail,
    DateTime? SubscribedUntilUtc, string SubscriptionState, decimal MonthlyPrice);

public sealed record SetTenantWhatsAppGatewayRequest(TenantWhatsAppGateway? Gateway);

/// <summary>Platform-admin oversight of centers: registrations are approved here.</summary>
public interface ITenantAdminService
{
    Task<IReadOnlyList<TenantAdminListItemDto>> ListAsync(TenantApprovalStatus? status, CancellationToken ct = default);
    Task ApproveAsync(Guid tenantId, CancellationToken ct = default);
    Task RejectAsync(Guid tenantId, CancellationToken ct = default);
    /// <summary>Suspends a center: blocks its users from logging in / refreshing and revokes
    /// their live sessions. Reversible via <see cref="ReactivateAsync"/>.</summary>
    Task DeactivateAsync(Guid tenantId, CancellationToken ct = default);
    Task ReactivateAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>Moves one center between WhatsApp gateways (the NexusWa pilot flag).
    /// Null restores the default — the classic WaPilot path exactly as before the pilot.
    /// Only the flag moves: each gateway's stored link survives a round trip untouched.</summary>
    Task SetWhatsAppGatewayAsync(Guid tenantId, TenantWhatsAppGateway? gateway, CancellationToken ct = default);
}

public sealed class TenantAdminService(
    IRepository<Tenant> tenants,
    IRepository<User> users,
    IRepository<RefreshToken> refreshTokens,
    IUnitOfWork unitOfWork,
    IClock clock,
    IEmailSender emailSender,
    IOptions<AppOptions> appOptions,
    IOptions<PlatformBillingOptions> billingOptions,
    ILogger<TenantAdminService> logger) : ITenantAdminService
{
    public async Task<IReadOnlyList<TenantAdminListItemDto>> ListAsync(
        TenantApprovalStatus? status, CancellationToken ct = default)
    {
        var query = tenants.Query();
        if (status is { } s) query = query.Where(t => t.ApprovalStatus == s);

        var rows = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new
            {
                t.Id, t.Name, t.ApprovalStatus, t.IsActive, t.CreatedAtUtc, t.ApprovedAtUtc,
                t.SubscribedUntilUtc, t.MonthlyPriceEgp,
                OwnerName = users.Query().Where(u => u.TenantId == t.Id)
                    .OrderBy(u => u.CreatedAtUtc).Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
                OwnerEmail = users.Query().Where(u => u.TenantId == t.Id)
                    .OrderBy(u => u.CreatedAtUtc).Select(u => u.Email).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var now = clock.UtcNow;
        var billing = billingOptions.Value;
        return rows.Select(t => new TenantAdminListItemDto(
            t.Id, t.Name, t.ApprovalStatus, t.IsActive, t.CreatedAtUtc, t.ApprovedAtUtc,
            t.OwnerName, t.OwnerEmail,
            t.SubscribedUntilUtc,
            PlatformBillingService.ComputeState(t.SubscribedUntilUtc, now, billing.GraceDays).State,
            t.MonthlyPriceEgp ?? billing.DefaultMonthlyPriceEgp)).ToList();
    }

    public async Task ApproveAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);

        tenant.ApprovalStatus = TenantApprovalStatus.Approved;
        tenant.ApprovedAtUtc = clock.UtcNow;

        // Approval starts the free trial; re-approving must never reset a paid subscription.
        tenant.SubscribedUntilUtc ??= clock.UtcNow.AddDays(billingOptions.Value.TrialDays);

        var owners = await users.Query().Where(u => u.TenantId == tenantId && !u.IsActive).ToListAsync(ct);
        foreach (var owner in owners)
            owner.IsActive = true;

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {TenantId} ({Name}) approved; {Count} user(s) activated",
            tenantId, tenant.Name, owners.Count);

        // Best-effort courtesy mail; approval is complete either way.
        if (emailSender.IsConfigured && owners.Count > 0)
        {
            var loginUrl = appOptions.Value.PublicWebUrl.TrimEnd('/') + "/login";
            foreach (var owner in owners)
                await emailSender.SendAsync(owner.Email,
                    "Muthabr — your center is approved / تم قبول السنتر في مثابر",
                    $"""
                     Hello {owner.FullName},

                     "{tenant.Name}" has been approved. You can sign in now: {loginUrl}

                     مرحبًا {owner.FullName}،
                     تم قبول "{tenant.Name}". يمكنك تسجيل الدخول الآن: {loginUrl}
                     """,
                    ct);
        }
    }

    public async Task RejectAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
        if (tenant.ApprovalStatus == TenantApprovalStatus.Approved)
            throw new ConflictException(ValidationMessages.L(
                "An approved center cannot be rejected.", "لا يمكن رفض سنتر تمت الموافقة عليه."));

        tenant.ApprovalStatus = TenantApprovalStatus.Rejected;
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {TenantId} ({Name}) rejected", tenantId, tenant.Name);
    }

    public async Task DeactivateAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
        if (!tenant.IsActive) return; // idempotent

        tenant.IsActive = false;

        // Cut live sessions: revoke every active refresh token for the center's users, so once
        // their short-lived access token expires they cannot renew it. The login/refresh gate in
        // AuthService then keeps them out until the center is reactivated.
        var userIds = await users.Query().Where(u => u.TenantId == tenantId).Select(u => u.Id).ToListAsync(ct);
        var activeTokens = await refreshTokens.Query()
            .Where(rt => userIds.Contains(rt.UserId) && rt.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
            token.RevokedAtUtc = clock.UtcNow;

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {TenantId} ({Name}) deactivated; {Count} session(s) revoked",
            tenantId, tenant.Name, activeTokens.Count);
    }

    public async Task ReactivateAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
        if (tenant.IsActive) return; // idempotent

        tenant.IsActive = true;
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {TenantId} ({Name}) reactivated", tenantId, tenant.Name);
    }

    public async Task SetWhatsAppGatewayAsync(
        Guid tenantId, TenantWhatsAppGateway? gateway, CancellationToken ct = default)
    {
        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
        if (tenant.WhatsAppGateway == gateway) return; // idempotent

        tenant.WhatsAppGateway = gateway;
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {TenantId} ({Name}) WhatsApp gateway set to {Gateway}",
            tenantId, tenant.Name, gateway?.ToString() ?? "default");
    }
}
