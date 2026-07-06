namespace TeacherOS.Application.Abstractions;

/// <summary>Identity of the caller, resolved from the JWT by the API layer.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? Email { get; }
    Guid? TenantId { get; }
    IReadOnlyCollection<string> Roles { get; }
    bool IsInRole(string role);
}

/// <summary>
/// Supplies the tenant scope for the current request. Separated from
/// <see cref="ICurrentUser"/> so persistence depends only on what it needs (ISP).
/// </summary>
public interface ITenantProvider
{
    Guid? TenantId { get; }
    /// <summary>True for platform admins, who may operate across tenants.</summary>
    bool BypassTenantScope { get; }
}

public interface IClock
{
    DateTime UtcNow { get; }
}
