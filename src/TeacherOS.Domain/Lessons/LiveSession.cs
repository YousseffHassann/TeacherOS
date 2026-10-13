using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Lessons;

/// <summary>Where a live lesson's video travels.</summary>
public enum LiveProvider
{
    /// <summary>The teacher goes live on their own YouTube channel and the app embeds the
    /// link. Free, but the video is only as private as an unlisted YouTube link.</summary>
    YouTube = 1,
    /// <summary>Cloudflare Stream: playback needs a short-lived signed URL and the recording
    /// becomes a protected lesson video. Billed per minute to the platform's own account,
    /// so a platform admin switches it on per center.</summary>
    Cloudflare = 2
}

public enum LiveSessionStatus
{
    Live = 1,
    Ended = 2
}

/// <summary>What became of an ended session's recording.</summary>
public enum LiveRecordingStatus
{
    /// <summary>The provider is still finishing the recording.</summary>
    Pending = 1,
    /// <summary>The recording is in the lesson's materials.</summary>
    Saved = 2,
    /// <summary>Nothing was broadcast, so there is nothing to save.</summary>
    Unavailable = 3
}

/// <summary>
/// One live broadcast of a lesson. Students of the lesson's audience watch it inside the
/// lesson page; when the teacher ends it, the recording joins the lesson's materials and the
/// students who really followed it are marked present.
/// </summary>
public class LiveSession : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    /// <summary>The staff user who went live; one protected broadcast at a time per host.</summary>
    public Guid HostUserId { get; set; }
    public LiveProvider Provider { get; set; }
    public LiveSessionStatus Status { get; set; } = LiveSessionStatus.Live;
    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }

    /// <summary><see cref="LiveProvider.YouTube"/>: the stream's watch link.</summary>
    public string? ExternalUrl { get; set; }
    /// <summary><see cref="LiveProvider.Cloudflare"/>: the live input the host broadcasts into
    /// (copied from their <see cref="LiveChannel"/> so the session keeps its own record).</summary>
    public string? ProviderInputId { get; set; }

    /// <summary>Null while the session is live.</summary>
    public LiveRecordingStatus? RecordingStatus { get; set; }
    /// <summary>The (first) lesson resource the recording was saved as.</summary>
    public Guid? RecordingResourceId { get; set; }
    /// <summary>When the provider was last asked for the recording — throttles the checks.</summary>
    public DateTime? RecordingCheckedAtUtc { get; set; }

    public Lesson? Lesson { get; set; }
    public ICollection<LiveSessionViewer> Viewers { get; set; } = new List<LiveSessionViewer>();
}

/// <summary>
/// One student's presence in a live session. <see cref="WatchedSeconds"/> grows only as fast
/// as wall-clock time between the player's heartbeats, so opening the stream for a moment is
/// not attending it.
/// </summary>
public class LiveSessionViewer : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LiveSessionId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime JoinedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
    public double WatchedSeconds { get; set; }
    /// <summary>Set when the session ends: the student stayed long enough to count as present.</summary>
    public bool Attended { get; set; }

    public LiveSession? Session { get; set; }
    public Student? Student { get; set; }
}

/// <summary>
/// A staff user's own Cloudflare live input, created on their first protected broadcast and
/// reused afterwards — so the streaming software is set up once, not per lesson. The input is
/// switched off between sessions, which keeps a leaked stream key useless and stops stray
/// broadcasts from piling up recordings that belong to no lesson.
/// </summary>
public class LiveChannel : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public required string ProviderInputId { get; set; }
}
