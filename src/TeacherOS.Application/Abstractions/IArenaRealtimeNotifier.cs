using TeacherOS.Application.Arena;

namespace TeacherOS.Application.Abstractions;

/// <summary>Who receives a game event: every player's portal login plus the center's staff.</summary>
public sealed record ArenaAudience(Guid TenantId, IReadOnlyList<Guid> UserIds);

/// <summary>
/// Pushes live-game transitions (lobby roster, question on screen, answer tally, reveal,
/// podium) to the room. Push is an enhancement: every client can re-fetch the arena
/// state over REST, so implementations must be fail-quiet. The API implements this
/// over SignalR; the no-op default keeps the application layer transport-agnostic.
/// </summary>
public interface IArenaRealtimeNotifier
{
    Task LobbyUpdatedAsync(ArenaAudience audience, ArenaLobbyDto lobby, CancellationToken ct = default);
    Task QuestionStartedAsync(ArenaAudience audience, ArenaLiveQuestionDto question, CancellationToken ct = default);
    Task AnswerCountChangedAsync(ArenaAudience audience, ArenaAnswerCountDto count, CancellationToken ct = default);
    Task RevealedAsync(ArenaAudience audience, ArenaRevealDto reveal, CancellationToken ct = default);
    Task FinishedAsync(ArenaAudience audience, ArenaFinalDto final, CancellationToken ct = default);
}

/// <summary>Default when no push transport is registered (tests, tooling).</summary>
public sealed class NullArenaRealtimeNotifier : IArenaRealtimeNotifier
{
    public Task LobbyUpdatedAsync(ArenaAudience audience, ArenaLobbyDto lobby, CancellationToken ct = default) => Task.CompletedTask;
    public Task QuestionStartedAsync(ArenaAudience audience, ArenaLiveQuestionDto question, CancellationToken ct = default) => Task.CompletedTask;
    public Task AnswerCountChangedAsync(ArenaAudience audience, ArenaAnswerCountDto count, CancellationToken ct = default) => Task.CompletedTask;
    public Task RevealedAsync(ArenaAudience audience, ArenaRevealDto reveal, CancellationToken ct = default) => Task.CompletedTask;
    public Task FinishedAsync(ArenaAudience audience, ArenaFinalDto final, CancellationToken ct = default) => Task.CompletedTask;
}
