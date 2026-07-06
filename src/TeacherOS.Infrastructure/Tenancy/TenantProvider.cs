using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Infrastructure.Tenancy;

/// <summary>Resolves the tenant scope for the current request from the authenticated principal.</summary>
public sealed class TenantProvider(ICurrentUser currentUser) : ITenantProvider
{
    public Guid? TenantId => currentUser.TenantId;
    public bool BypassTenantScope => currentUser.IsInRole(RoleNames.PlatformAdmin);
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
