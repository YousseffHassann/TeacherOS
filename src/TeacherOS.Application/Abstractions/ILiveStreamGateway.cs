namespace TeacherOS.Application.Abstractions;

/// <summary>What the broadcaster's streaming software needs: the RTMPS server and its secret key.</summary>
public sealed record LiveIngest(string ServerUrl, string StreamKey);

/// <summary>
/// One video the provider recorded from a live input. <see cref="IsLive"/> = the broadcast
/// feeding it is still running; <see cref="IsReady"/> = it can be played on demand.
/// </summary>
public sealed record LiveRecording(
    string VideoId, bool IsReady, bool IsLive, double DurationSeconds, DateTime CreatedUtc);

/// <summary>
/// The protected live-streaming provider (Cloudflare Stream). The app never carries video:
/// the host broadcasts straight into a provider "live input", students play it from the
/// provider, and this port only manages inputs, signs playback URLs and finds recordings.
/// Calls throw when the provider refuses or is unreachable — callers decide what is fatal.
/// </summary>
public interface ILiveStreamGateway
{
    /// <summary>False until the platform's provider account is configured; every other
    /// member throws in that state.</summary>
    bool IsConfigured { get; }

    /// <summary>Creates a recorded, signed-playback-only live input and returns its id.</summary>
    Task<string> CreateInputAsync(string name, CancellationToken ct = default);

    Task<LiveIngest> GetIngestAsync(string inputId, CancellationToken ct = default);

    /// <summary>A disabled input refuses broadcasts — it is only open while a session runs.</summary>
    Task SetInputEnabledAsync(string inputId, bool enabled, CancellationToken ct = default);

    /// <summary>Every video recorded from the input, the one still on air included.</summary>
    Task<IReadOnlyList<LiveRecording>> ListRecordingsAsync(string inputId, CancellationToken ct = default);

    /// <summary>Makes a recording playable through signed URLs only.</summary>
    Task ProtectVideoAsync(string videoId, CancellationToken ct = default);

    /// <summary>Deletes a recording at the provider, ending its storage charge.</summary>
    Task DeleteVideoAsync(string videoId, CancellationToken ct = default);

    /// <summary>
    /// A signed HLS manifest URL for a live input or a recording, valid for
    /// <paramref name="lifetime"/> (the provider caps it at 24 hours). Signed locally — no
    /// provider call — so a whole class joining at once costs nothing.
    /// </summary>
    string CreatePlaybackUrl(string inputOrVideoId, TimeSpan lifetime);
}
