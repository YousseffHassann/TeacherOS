using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public sealed record LessonSessionRequest(Guid GroupId, DateTime? SessionDateUtc);
public sealed record LessonSessionDto(Guid Id, Guid GroupId, string GroupName, DateTime? SessionDateUtc);

public sealed record CreateLessonRequest(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonSessionRequest>? Sessions = null);

public sealed record UpdateLessonRequest(
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonSessionRequest>? Sessions = null);

public sealed record LessonListItemDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    Guid? GroupId,
    string? GroupName,
    string Title,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    int ResourceCount,
    IReadOnlyList<LessonSessionDto>? Sessions = null,
    // Student portal only: an earlier lesson's quiz has not been passed yet.
    bool IsLocked = false,
    string? LockedByExamTitle = null,
    // Student portal only: video watch progress for the lesson card.
    int VideoCount = 0,
    int WatchedVideoCount = 0,
    // Student portal only: why the lesson is locked ("Quiz" | "Videos") and which
    // earlier lesson holds the gate.
    string? LockKind = null,
    Guid? LockedByLessonId = null,
    string? LockedByLessonTitle = null,
    // Cover image: a signed per-user URL (see ISignedImageUrls), null when the teacher
    // uploaded none — the SPA then draws a generated cover from the title and brand colour.
    bool HasPoster = false,
    string? PosterUrl = null,
    // Student portal only: published within the last week, for the "new" ribbon.
    bool IsNew = false,
    // Student portal only: the student enrolled in this lesson on their own, and until when
    // (null = for good). LockKind "Purchase" marks a purchase-only lesson still to buy.
    bool IsOwned = false,
    DateTime? AccessExpiresAtUtc = null,
    // The price of enrolling in the lesson alone; null when it is not sold separately.
    decimal? Price = null);

public sealed record LessonDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    Guid? GroupId,
    string? GroupName,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonResourceDto> Resources,
    IReadOnlyList<LessonSessionDto>? Sessions = null,
    bool HasPoster = false,
    string? PosterUrl = null);

public sealed record LessonResourceDto(
    Guid Id,
    LessonResourceType ResourceType,
    string FileName,
    string? ContentType,
    long? FileSizeBytes,
    string? ExternalUrl,
    int SortOrder,
    // True when an Office document has a rendered PDF, so the client shows it in the
    // pdf.js viewer instead of the download-only iframe fallback.
    bool PdfPreview,
    // Student portal only: the caller's own watch progress (videos that were started).
    ResourceWatchDto? Watch = null,
    // Videos only: viewing-sitting budget per student. Null = unlimited.
    int? MaxViews = null);

/// <summary>An incoming upload, decoupled from ASP.NET's IFormFile (clean architecture).</summary>
public sealed record FileUpload(Stream Content, string FileName, string? ContentType, long Length);

public sealed record AddLinkResourceRequest(string Url, string Title);

/// <summary>Short-lived playback grant for one resource and one user.</summary>
public sealed record ResourceAccessDto(
    Guid ResourceId,
    LessonResourceType ResourceType,
    string StreamUrl,
    int ExpiresInSeconds,
    // True for a recording kept at the streaming provider: StreamUrl is then an absolute,
    // signed HLS manifest URL rather than a path on this API.
    bool Hls = false);

// --- Video watch tracking ---

/// <summary>A played interval of a video, in seconds from its start.</summary>
public sealed record WatchRange(double Start, double End);

/// <summary>
/// A progress report from the player: the intervals actually played in this viewing
/// session (already merged client-side), plus the current position and the duration
/// read from the video's metadata.
/// </summary>
public sealed record ReportWatchProgressRequest(
    double DurationSeconds,
    double PositionSeconds,
    IReadOnlyList<WatchRange>? Ranges);

/// <summary>One student's accumulated watch state for one video.</summary>
public sealed record ResourceWatchDto(
    Guid ResourceId,
    double WatchedSeconds,
    double DurationSeconds,
    double LastPositionSeconds,
    bool Completed,
    int ViewsUsed = 0);

public sealed record StudentWatchDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    double WatchedSeconds,
    int WatchedPercent,
    DateTime? CompletedAtUtc,
    DateTime? LastWatchedAtUtc,
    int ViewsUsed = 0);

public sealed record ResourceWatchReportDto(
    Guid ResourceId,
    string FileName,
    double DurationSeconds,
    IReadOnlyList<StudentWatchDto> Students,
    int? MaxViews = null);

/// <summary>Staff: per-student viewing budget for one video. Null clears the limit.</summary>
public sealed record SetViewLimitRequest(int? MaxViews);

/// <summary>Per-student coverage of every video in a lesson, unwatched students included.</summary>
public sealed record LessonWatchReportDto(Guid LessonId, IReadOnlyList<ResourceWatchReportDto> Resources);

/// <summary>One video of a lesson, as one student has watched it.</summary>
public sealed record StudentVideoWatchDto(
    Guid ResourceId,
    string FileName,
    double DurationSeconds,
    double WatchedSeconds,
    int WatchedPercent,
    DateTime? CompletedAtUtc,
    DateTime? LastWatchedAtUtc,
    int ViewsUsed,
    int? MaxViews);

/// <summary>A lesson delivered to the student, with their progress on each of its videos.</summary>
public sealed record StudentLessonWatchDto(
    Guid LessonId,
    string LessonTitle,
    string CourseTitle,
    string? GroupName,
    DateTime? LessonDateUtc,
    IReadOnlyList<StudentVideoWatchDto> Videos);

/// <summary>
/// One student's progress on every published video delivered to them, grouped by lesson
/// (newest first). <see cref="VideoCount"/> and <see cref="CompletedCount"/> summarise the list.
/// </summary>
public sealed record StudentWatchReportDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    int VideoCount,
    int CompletedCount,
    IReadOnlyList<StudentLessonWatchDto> Lessons);
