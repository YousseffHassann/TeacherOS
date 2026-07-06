using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Infrastructure;

/// <summary>Adapts the HTTP context principal to the application-layer <see cref="ICurrentUser"/>.</summary>
public sealed class CurrentUserService(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirst(AppClaimTypes.UserId)?.Value, out var id) ? id : null;

    public string? Email => Principal?.FindFirst(AppClaimTypes.Email)?.Value;

    public Guid? TenantId =>
        Guid.TryParse(Principal?.FindFirst(AppClaimTypes.TenantId)?.Value, out var id) ? id : null;

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll(AppClaimTypes.Role).Select(c => c.Value).ToArray() ?? [];

    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);
}
