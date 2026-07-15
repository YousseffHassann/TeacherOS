namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Lets a background job — which runs with no HTTP request, so no authenticated principal —
/// establish the tenant/user scope that <see cref="ICurrentUser"/> and the tenant query
/// filter read. Registered scoped, so each Hangfire job gets its own isolated context.
/// </summary>
public interface IExecutionContextOverride
{
    bool IsActive { get; }
    Guid? TenantId { get; }
    Guid? UserId { get; }
    IReadOnlyCollection<string> Roles { get; }

    /// <summary>Establishes the scope for the current job. Called once at the start of the job.</summary>
    void Set(Guid tenantId, Guid? userId, IReadOnlyCollection<string>? roles = null);
}
