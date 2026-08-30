using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Lessons;

/// <summary>
/// One student's viewing record for one video resource. <see cref="WatchedSeconds"/> is the
/// unique playback time actually covered — the client reports the intervals it really played
/// and the server unions them with what is stored, so seeking to the end or re-watching a
/// part never inflates coverage. <see cref="CompletedAtUtc"/> is set once, when coverage
/// reaches (approximately) the whole video.
/// </summary>
public class LessonResourceWatch : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonResourceId { get; set; }
    public Guid StudentId { get; set; }
    /// <summary>Merged played intervals as a JSON array of [start, end] second pairs.</summary>
    public string? WatchedRangesJson { get; set; }
    /// <summary>Unique seconds of the video actually played (sum of the merged intervals).</summary>
    public double WatchedSeconds { get; set; }
    /// <summary>Video duration as reported by the player's metadata.</summary>
    public double DurationSeconds { get; set; }
    /// <summary>Last playback position, so the player can resume where the student left off.</summary>
    public double LastPositionSeconds { get; set; }
    /// <summary>When coverage first reached the completion threshold; null while unfinished.</summary>
    public DateTime? CompletedAtUtc { get; set; }
    /// <summary>
    /// Viewing sittings used. Grants close together count as one sitting; the count is
    /// checked against <see cref="LessonResource.MaxViews"/> and can be reset by staff.
    /// </summary>
    public int ViewCount { get; set; }
    /// <summary>When the student last opened the video (starts or extends a sitting).</summary>
    public DateTime? LastViewAtUtc { get; set; }

    public LessonResource? Resource { get; set; }
    public Student? Student { get; set; }
}
