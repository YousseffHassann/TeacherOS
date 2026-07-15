using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Adapts the HTTP context principal to the application-layer <see cref="ICurrentUser"/>.
/// When a background job has established an <see cref="IExecutionContextOverride"/> (no HTTP
/// request is present), that scope wins — this is what keeps Hangfire jobs tenant-isolated.
/// </summary>
public sealed class CurrentUserService(
    IHttpContextAccessor httpContextAccessor,
    IExecutionContextOverride executionContext) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated =>
        executionContext.IsActive || (Principal?.Identity?.IsAuthenticated ?? false);

    public Guid? UserId =>
        executionContext.IsActive
            ? executionContext.UserId
            : Guid.TryParse(Principal?.FindFirst(AppClaimTypes.UserId)?.Value, out var id) ? id : null;

    public string? Email =>
        executionContext.IsActive ? null : Principal?.FindFirst(AppClaimTypes.Email)?.Value;

    public Guid? TenantId =>
        executionContext.IsActive
            ? executionContext.TenantId
            : Guid.TryParse(Principal?.FindFirst(AppClaimTypes.TenantId)?.Value, out var id) ? id : null;

    public IReadOnlyCollection<string> Roles =>
        executionContext.IsActive
            ? executionContext.Roles
            : Principal?.FindAll(AppClaimTypes.Role).Select(c => c.Value).ToArray() ?? [];

    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);
}
