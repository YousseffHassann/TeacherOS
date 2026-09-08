using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;

namespace TeacherOS.Api.Hubs;

/// <summary>
/// Pushes live-game transitions to the room. Push-only, like the other hubs: joining and
/// answering go through REST, which decides who is in the game; the service then addresses
/// each event to the players' user groups plus the center's staff group, so a connection
/// never has to prove membership here and a guessed arena id yields nothing.
/// </summary>
[Authorize] // students play, staff host; parents never connect (they read the league over REST)
public sealed class ArenaHub : Hub
{
    public const string LobbyEvent = "arenaLobby";
    public const string QuestionEvent = "arenaQuestion";
    public const string AnswerCountEvent = "arenaAnswers";
    public const string RevealEvent = "arenaReveal";
    public const string FinishedEvent = "arenaFinished";

    public static string UserGroup(Guid userId) => $"user:{userId:N}";
    public static string StaffGroup(Guid tenantId) => $"staff:{tenantId:N}";

    public override async Task OnConnectedAsync()
    {
        var userClaim = Context.User?.FindFirst(AppClaimTypes.UserId)?.Value;
        if (Guid.TryParse(userClaim, out var userId))
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));

        var isStaff = Context.User?.IsInRole(RoleNames.Teacher) == true ||
                      Context.User?.IsInRole(RoleNames.CenterAdmin) == true ||
                      Context.User?.IsInRole(RoleNames.PlatformAdmin) == true;
        var tenantClaim = Context.User?.FindFirst(AppClaimTypes.TenantId)?.Value;
        if (isStaff && Guid.TryParse(tenantClaim, out var tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup(tenantId));

        await base.OnConnectedAsync();
    }
}
