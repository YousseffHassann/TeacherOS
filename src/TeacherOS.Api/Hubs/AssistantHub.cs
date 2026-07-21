using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Hubs;

/// <summary>
/// Pushes the assistant's live agent-loop progress ("creating group A…") to the teacher
/// who asked. Each connection joins a group scoped to its USER — progress is personal,
/// unlike the tenant-wide document pipeline.
/// </summary>
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class AssistantHub : Hub
{
    public const string EventName = "assistantProgress";

    public static string UserGroup(Guid userId) => $"user:{userId:N}";

    public override async Task OnConnectedAsync()
    {
        var userClaim = Context.User?.FindFirst(AppClaimTypes.UserId)?.Value;
        if (Guid.TryParse(userClaim, out var userId))
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        await base.OnConnectedAsync();
    }
}
