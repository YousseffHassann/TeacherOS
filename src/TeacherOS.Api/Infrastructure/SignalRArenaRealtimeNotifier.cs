using Microsoft.AspNetCore.SignalR;
using TeacherOS.Api.Hubs;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Arena;

namespace TeacherOS.Api.Infrastructure;

/// <summary>SignalR implementation of the live-game push seam. Fail-quiet by design: a
/// broken push must never fail the host's click — clients re-fetch state over REST.</summary>
public sealed class SignalRArenaRealtimeNotifier(
    IHubContext<ArenaHub> hub,
    ILogger<SignalRArenaRealtimeNotifier> logger) : IArenaRealtimeNotifier
{
    public Task LobbyUpdatedAsync(ArenaAudience audience, ArenaLobbyDto lobby, CancellationToken ct = default) =>
        SendAsync(audience, ArenaHub.LobbyEvent, lobby, ct);

    public Task QuestionStartedAsync(ArenaAudience audience, ArenaLiveQuestionDto question, CancellationToken ct = default) =>
        SendAsync(audience, ArenaHub.QuestionEvent, question, ct);

    public Task AnswerCountChangedAsync(ArenaAudience audience, ArenaAnswerCountDto count, CancellationToken ct = default) =>
        SendAsync(audience, ArenaHub.AnswerCountEvent, count, ct);

    public Task RevealedAsync(ArenaAudience audience, ArenaRevealDto reveal, CancellationToken ct = default) =>
        SendAsync(audience, ArenaHub.RevealEvent, reveal, ct);

    public Task FinishedAsync(ArenaAudience audience, ArenaFinalDto final, CancellationToken ct = default) =>
        SendAsync(audience, ArenaHub.FinishedEvent, final, ct);

    private async Task SendAsync(ArenaAudience audience, string eventName, object payload, CancellationToken ct)
    {
        try
        {
            var groups = new List<string>(audience.UserIds.Count + 1) { ArenaHub.StaffGroup(audience.TenantId) };
            groups.AddRange(audience.UserIds.Select(ArenaHub.UserGroup));
            await hub.Clients.Groups(groups).SendAsync(eventName, payload, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Arena push {Event} failed", eventName);
        }
    }
}
