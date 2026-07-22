using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Hubs;

/// <summary>
/// Pushes new direct messages live. Portal users (students/parents) listen on their own
/// user group; staff connections additionally join a tenant-wide staff group because the
/// inbox is shared — any teacher/admin of the center sees every thread update.
/// Push-only like the other hubs: sending goes through REST.
/// </summary>
[Authorize] // every signed-in role chats; per-thread access is enforced by the REST endpoints
public sealed class ChatHub : Hub
{
    public const string MessageEvent = "chatMessage";

    public static string UserGroup(Guid userId) => $"user:{userId:N}";
    public static string StaffGroup(Guid tenantId) => $"staff:{tenantId:N}";

    public override async Task OnConnectedAsync()
    {
        var userClaim = Context.User?.FindFirst(AppClaimTypes.UserId)?.Value;
        if (Guid.TryParse(userClaim, out var userId))
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));

        var isStaff = Context.User?.IsInRole(RoleNames.Teacher) == true ||
                      Context.User?.IsInRole(RoleNames.CenterAdmin) == true;
        var tenantClaim = Context.User?.FindFirst(AppClaimTypes.TenantId)?.Value;
        if (isStaff && Guid.TryParse(tenantClaim, out var tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup(tenantId));

        await base.OnConnectedAsync();
    }
}
