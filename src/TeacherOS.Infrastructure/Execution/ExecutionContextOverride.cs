using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Execution;

/// <summary>
/// Scoped, mutable holder for a background job's tenant/user identity. Registered scoped so
/// each Hangfire job execution gets its own; <see cref="ICurrentUser"/> consults it first,
/// which in turn drives the tenant query filter — keeping jobs correctly tenant-isolated.
/// </summary>
public sealed class ExecutionContextOverride : IExecutionContextOverride
{
    public bool IsActive { get; private set; }
    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public IReadOnlyCollection<string> Roles { get; private set; } = [];

    public void Set(Guid tenantId, Guid? userId, IReadOnlyCollection<string>? roles = null)
    {
        TenantId = tenantId;
        UserId = userId;
        Roles = roles ?? [];
        IsActive = true;
    }
}
