using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Hubs;

/// <summary>
/// Pushes extraction-pipeline progress to the teacher's browser. Each connection joins a
/// group scoped to its tenant, so a center only ever receives its own documents' updates.
/// </summary>
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class DocumentProcessingHub : Hub
{
    public const string EventName = "documentProcessing";

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId:N}";

    public override async Task OnConnectedAsync()
    {
        var tenantClaim = Context.User?.FindFirst(AppClaimTypes.TenantId)?.Value;
        if (Guid.TryParse(tenantClaim, out var tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        await base.OnConnectedAsync();
    }
}
