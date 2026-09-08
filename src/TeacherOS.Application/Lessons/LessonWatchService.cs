using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Lessons;

public interface ILessonWatchService
{
    /// <summary>
    /// Records a student's playback progress for a video resource and returns the updated
    /// watch state. Staff previews are not tracked — the call returns null for staff.
    /// </summary>
    Task<ResourceWatchDto?> ReportProgressAsync(Guid resourceId, ReportWatchProgressRequest request, CancellationToken ct = default);

    /// <summary>Per-student watch coverage of every video in the lesson, unwatched students included.</summary>
    Task<LessonWatchReportDto> GetLessonReportAsync(Guid lessonId, CancellationToken ct = default);

    /// <summary>
    /// Staff: one student's progress on every published video delivered to them, grouped
    /// by lesson. Lessons without videos are omitted; unstarted videos are listed at 0%.
    /// </summary>
    Task<StudentWatchReportDto> GetStudentReportAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>
    /// Counts a viewing sitting for a student opening a video, enforcing the resource's
    /// <see cref="LessonResource.MaxViews"/>. Grants within one sitting window count once,
    /// so a refresh or grant renewal never burns a view. Throws when the budget is spent.
    /// </summary>
    Task RegisterViewAsync(LessonResource resource, Guid studentId, CancellationToken ct = default);

    /// <summary>Staff: gives the student their viewing budget back. Watch progress is kept.</summary>
    Task ResetViewsAsync(Guid resourceId, Guid studentId, CancellationToken ct = default);

    /// <summary>
    /// Staff: credits the student with having watched the video, opening every gate that
    /// depends on it — for students who watched before tracking existed, or watched
    /// together in class. Idempotent; an earned completion is never overwritten.
    /// </summary>
    Task MarkWatchedAsync(Guid resourceId, Guid studentId, CancellationToken ct = default);

    /// <summary>
    /// Credits every video of the lesson as watched for the given students. Called when a
    /// student attends the lesson in person: the watch requirement exists for students
    /// following the recording online, so sitting the class opens the same gates.
    /// Idempotent; an earned completion is never overwritten.
    /// </summary>
    Task MarkLessonWatchedAsync(Guid lessonId, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}

/// <summary>
/// Video watch tracking. What makes "watched the whole video" trustworthy:
/// - The client reports the intervals it actually played; the server unions them with the
///   stored intervals, so seeking to the end or replaying one part never counts as coverage.
/// - Coverage can only grow as fast as wall-clock time allows (max playback rate + slack);
///   an implausible report updates the resume position but not the coverage, so a crafted
///   request cannot mark a video watched without spending the time.
/// - Completion is coverage of <see cref="CompletionFraction"/> of the duration, leaving
///   room for skipped credits/outros while still meaning "watched the whole video".
/// </summary>
public sealed class LessonWatchService(
    IRepository<Lesson> lessons,
    IRepository<LessonResource> resources,
    IRepository<LessonResourceWatch> watches,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock) : ILessonWatchService
{
    /// <summary>Unique coverage that counts as having watched the whole video.</summary>
    public const double CompletionFraction = 0.95;
    /// <summary>Played intervals separated by less than this many seconds are merged.</summary>
    private const double MergeEpsilonSeconds = 0.75;
    private const double MaxDurationSeconds = 24 * 3600;
    private const int MaxRangesPerReport = 2000;
    // Plausibility clamp: coverage growth per report is limited to elapsed wall-clock time
    // at the fastest playback rate the player offers, plus slack for reporting intervals.
    private const double MaxPlaybackRate = 2.0;
    private const double ClockSlackSeconds = 45;
    // Grants this close together are one sitting: a page refresh, a grant renewal or a
    // short break must not burn one of the student's limited views.
    private static readonly TimeSpan ViewSittingWindow = TimeSpan.FromMinutes(30);

    public async Task<ResourceWatchDto?> ReportProgressAsync(
        Guid resourceId, ReportWatchProgressRequest request, CancellationToken ct = default)
    {
        if (currentUser.IsInRole(RoleNames.Teacher) ||
            currentUser.IsInRole(RoleNames.CenterAdmin) ||
            currentUser.IsInRole(RoleNames.PlatformAdmin))
            return null; // staff previews are not tracked

        var resource = await resources.Query()
            .Include(r => r.Lesson).ThenInclude(l => l!.Sessions)
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);
        if (resource.ResourceType != LessonResourceType.Video)
            throw new ConflictException("Watch progress is only tracked for videos.");

        var lesson = resource.Lesson!;
        if (!lesson.IsPublished)
            throw new ForbiddenAccessException(ValidationMessages.L("This lesson is not published.", "هذا الدرس غير منشور."));

        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));
        var enrolled = await enrollments.Query().AnyAsync(LessonAudience.EnrolledIn(lesson, student.Id), ct);
        if (!enrolled)
            throw new ForbiddenAccessException(ValidationMessages.L("You are not enrolled in this lesson's group.", "أنت غير مسجّل في مجموعة هذا الدرس."));

        var duration = request.DurationSeconds;
        if (!double.IsFinite(duration) || duration <= 0 || duration > MaxDurationSeconds)
            throw new ConflictException("Invalid video duration.");
        if (request.Ranges is { Count: > MaxRangesPerReport })
            throw new ConflictException("Too many played ranges in one report.");

        var watch = await watches.Query()
            .FirstOrDefaultAsync(w => w.LessonResourceId == resourceId && w.StudentId == student.Id, ct);
        var isNew = watch is null;
        if (watch is null)
        {
            watch = new LessonResourceWatch
            {
                TenantId = resource.TenantId,
                LessonResourceId = resource.Id,
                StudentId = student.Id
            };
            await watches.AddAsync(watch, ct);
        }

        var now = clock.UtcNow;
        var position = request.PositionSeconds;
        watch.DurationSeconds = duration;
        watch.LastPositionSeconds = double.IsFinite(position) ? Math.Clamp(position, 0, duration) : 0;

        var merged = MergeRanges(ParseRanges(watch.WatchedRangesJson), request.Ranges ?? [], duration);
        var covered = merged.Sum(r => r.End - r.Start);
        // Audit timestamps are stamped at save, so a brand-new row has no baseline yet:
        // its first report only gets the slack allowance (the player establishes the row
        // with an empty report as soon as metadata loads, so real viewers lose nothing).
        var elapsed = isNew ? 0 : Math.Max(0, (now - (watch.UpdatedAtUtc ?? watch.CreatedAtUtc)).TotalSeconds);
        var allowedGrowth = elapsed * MaxPlaybackRate + ClockSlackSeconds;
        if (covered - watch.WatchedSeconds <= allowedGrowth)
        {
            watch.WatchedRangesJson = SerializeRanges(merged);
            watch.WatchedSeconds = covered;
            if (watch.CompletedAtUtc is null && covered >= CompletionFraction * duration)
                watch.CompletedAtUtc = now;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(watch);
    }

    public async Task<LessonWatchReportDto> GetLessonReportAsync(Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await lessons.Query()
            .Include(l => l.Sessions)
            .FirstOrDefaultAsync(l => l.Id == lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        var videos = await resources.Query()
            .Where(r => r.LessonId == lessonId && r.ResourceType == LessonResourceType.Video)
            .OrderBy(r => r.SortOrder)
            .Select(r => new { r.Id, r.FileName, r.MaxViews })
            .ToListAsync(ct);
        if (videos.Count == 0) return new LessonWatchReportDto(lessonId, []);

        var audienceIds = await enrollments.Query()
            .Where(LessonAudience.AudienceOf(lesson))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
        var names = await students.Query()
            .Where(s => audienceIds.Contains(s.Id))
            .Select(s => new { s.Id, s.FirstName, s.LastName, s.FirstNameAr, s.LastNameAr })
            .ToListAsync(ct);

        var videoIds = videos.Select(v => v.Id).ToList();
        var byResource = (await watches.Query()
            .Where(w => videoIds.Contains(w.LessonResourceId))
            .ToListAsync(ct))
            .ToLookup(w => w.LessonResourceId);

        var report = videos.Select(v =>
        {
            var perStudent = byResource[v.Id].ToDictionary(w => w.StudentId);
            var duration = perStudent.Values.Select(w => w.DurationSeconds).DefaultIfEmpty(0).Max();
            var rows = names
                .OrderBy(n => n.FirstName).ThenBy(n => n.LastName)
                .Select(n =>
                {
                    perStudent.TryGetValue(n.Id, out var w);
                    return new StudentWatchDto(
                        n.Id,
                        $"{n.FirstName} {n.LastName}",
                        NullIfEmpty($"{n.FirstNameAr} {n.LastNameAr}".Trim()),
                        Math.Round(w?.WatchedSeconds ?? 0, 1),
                        PercentOf(w),
                        w?.CompletedAtUtc,
                        w is null ? null : w.UpdatedAtUtc ?? w.CreatedAtUtc,
                        w?.ViewCount ?? 0);
                })
                .ToList();
            return new ResourceWatchReportDto(v.Id, v.FileName, duration, rows, v.MaxViews);
        }).ToList();

        return new LessonWatchReportDto(lessonId, report);
    }

    public async Task<StudentWatchReportDto> GetStudentReportAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.Query()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FirstName, s.LastName, s.FirstNameAr, s.LastNameAr })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        var studentName = $"{student.FirstName} {student.LastName}";
        var studentNameAr = NullIfEmpty($"{student.FirstNameAr} {student.LastNameAr}".Trim());

        // Same audience rule the portal applies: only the videos the student can actually open.
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        var groupIds = scope.Select(s => s.GroupId).ToHashSet();
        var courseIds = scope.Select(s => s.CourseId).ToHashSet();

        var delivered = await lessons.Query()
            .Where(l => l.IsPublished)
            .Where(LessonAudience.DeliveredTo(groupIds, courseIds))
            .Where(l => l.Resources.Any(r => r.ResourceType == LessonResourceType.Video))
            .OrderByDescending(l => l.LessonDateUtc ?? l.CreatedAtUtc)
            .Select(l => new
            {
                l.Id, l.Title, CourseTitle = l.Course!.Title,
                GroupName = l.Group != null ? l.Group.Name : null,
                l.LessonDateUtc,
                Videos = l.Resources
                    .Where(r => r.ResourceType == LessonResourceType.Video)
                    .OrderBy(r => r.SortOrder)
                    .Select(r => new { r.Id, r.FileName, r.MaxViews })
                    .ToList()
            })
            .ToListAsync(ct);
        if (delivered.Count == 0)
            return new StudentWatchReportDto(student.Id, studentName, studentNameAr, 0, 0, []);

        var videoIds = delivered.SelectMany(l => l.Videos.Select(v => v.Id)).ToList();
        var byResource = await watches.Query()
            .Where(w => w.StudentId == studentId && videoIds.Contains(w.LessonResourceId))
            .ToDictionaryAsync(w => w.LessonResourceId, ct);

        var report = delivered.Select(l => new StudentLessonWatchDto(
            l.Id, l.Title, l.CourseTitle, l.GroupName, l.LessonDateUtc,
            l.Videos.Select(v =>
            {
                byResource.TryGetValue(v.Id, out var w);
                return new StudentVideoWatchDto(
                    v.Id,
                    v.FileName,
                    w?.DurationSeconds ?? 0,
                    Math.Round(w?.WatchedSeconds ?? 0, 1),
                    PercentOf(w),
                    w?.CompletedAtUtc,
                    w is null ? null : w.UpdatedAtUtc ?? w.CreatedAtUtc,
                    w?.ViewCount ?? 0,
                    v.MaxViews);
            }).ToList()))
            .ToList();

        return new StudentWatchReportDto(
            student.Id, studentName, studentNameAr,
            videoIds.Count,
            report.Sum(l => l.Videos.Count(v => v.CompletedAtUtc is not null)),
            report);
    }

    public async Task RegisterViewAsync(LessonResource resource, Guid studentId, CancellationToken ct = default)
    {
        var watch = await watches.Query()
            .FirstOrDefaultAsync(w => w.LessonResourceId == resource.Id && w.StudentId == studentId, ct);
        var now = clock.UtcNow;
        var sameSitting = watch?.LastViewAtUtc is { } last && now - last < ViewSittingWindow;

        // An active sitting may always continue — the limit only stops NEW sittings, so a
        // student is never cut off in the middle of the viewing that spent their last view.
        if (!sameSitting && resource.MaxViews is { } limit && (watch?.ViewCount ?? 0) >= limit)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "You have reached the viewing limit for this video — ask your teacher to reset it.",
                "وصلت إلى الحد الأقصى لمشاهدات هذا الفيديو — اطلب من معلمك إعادة التعيين."));

        if (watch is null)
        {
            watch = new LessonResourceWatch
            {
                TenantId = resource.TenantId,
                LessonResourceId = resource.Id,
                StudentId = studentId
            };
            await watches.AddAsync(watch, ct);
        }
        if (!sameSitting) watch.ViewCount++;
        watch.LastViewAtUtc = now;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkWatchedAsync(Guid resourceId, Guid studentId, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);
        if (resource.ResourceType != LessonResourceType.Video)
            throw new ConflictException(ValidationMessages.L(
                "Only videos can be marked as watched.", "الفيديوهات فقط يمكن اعتماد مشاهدتها."));
        if (!await students.Query().AnyAsync(s => s.Id == studentId, ct))
            throw new NotFoundException(nameof(Student), studentId);

        var watch = await watches.Query()
            .FirstOrDefaultAsync(w => w.LessonResourceId == resourceId && w.StudentId == studentId, ct);
        if (watch?.CompletedAtUtc is not null) return; // already watched — nothing to override

        if (watch is null)
        {
            watch = new LessonResourceWatch
            {
                TenantId = resource.TenantId,
                LessonResourceId = resource.Id,
                StudentId = studentId
            };
            await watches.AddAsync(watch, ct);
        }
        watch.CompletedAtUtc = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkLessonWatchedAsync(
        Guid lessonId, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        var ids = studentIds.Distinct().ToList();
        if (ids.Count == 0) return;

        var videos = await resources.Query()
            .Where(r => r.LessonId == lessonId && r.ResourceType == LessonResourceType.Video)
            .Select(r => new { r.Id, r.TenantId })
            .ToListAsync(ct);
        if (videos.Count == 0) return;

        var videoIds = videos.Select(v => v.Id).ToList();
        var existing = await watches.Query()
            .Where(w => videoIds.Contains(w.LessonResourceId) && ids.Contains(w.StudentId))
            .ToListAsync(ct);
        var byKey = existing.ToDictionary(w => (w.LessonResourceId, w.StudentId));

        var now = clock.UtcNow;
        foreach (var video in videos)
        foreach (var studentId in ids)
        {
            if (byKey.TryGetValue((video.Id, studentId), out var watch))
            {
                watch.CompletedAtUtc ??= now; // an earned completion keeps its moment
            }
            else
            {
                await watches.AddAsync(new LessonResourceWatch
                {
                    TenantId = video.TenantId,
                    LessonResourceId = video.Id,
                    StudentId = studentId,
                    CompletedAtUtc = now
                }, ct);
            }
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task ResetViewsAsync(Guid resourceId, Guid studentId, CancellationToken ct = default)
    {
        var watch = await watches.Query()
            .FirstOrDefaultAsync(w => w.LessonResourceId == resourceId && w.StudentId == studentId, ct);
        if (watch is null) return; // nothing consumed, nothing to reset

        watch.ViewCount = 0;
        watch.LastViewAtUtc = null;
        await unitOfWork.SaveChangesAsync(ct);
    }

    private static int PercentOf(LessonResourceWatch? w) =>
        w is null ? 0
        // Completed stays 100% even under the 95% threshold — and even with no duration at
        // all, as when staff credit a video the student never opened online.
        : w.CompletedAtUtc is not null ? 100
        : w.DurationSeconds <= 0 ? 0
        : (int)Math.Clamp(Math.Round(100 * w.WatchedSeconds / w.DurationSeconds), 0, 100);

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    internal static ResourceWatchDto ToDto(LessonResourceWatch w) => new(
        w.LessonResourceId,
        Math.Round(w.WatchedSeconds, 1),
        w.DurationSeconds,
        w.LastPositionSeconds,
        w.CompletedAtUtc is not null,
        w.ViewCount);

    private static List<WatchRange> ParseRanges(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try
        {
            var pairs = JsonSerializer.Deserialize<double[][]>(json) ?? [];
            return pairs.Where(p => p.Length == 2).Select(p => new WatchRange(p[0], p[1])).ToList();
        }
        catch (JsonException)
        {
            return []; // a corrupt row loses history rather than blocking progress forever
        }
    }

    private static string SerializeRanges(IReadOnlyList<WatchRange> ranges) =>
        JsonSerializer.Serialize(ranges.Select(r => new[] { Math.Round(r.Start, 1), Math.Round(r.End, 1) }));

    /// <summary>Union of stored and newly reported intervals, clamped to the video's duration.</summary>
    public static List<WatchRange> MergeRanges(
        IEnumerable<WatchRange> stored, IEnumerable<WatchRange> reported, double duration)
    {
        var all = stored.Concat(reported)
            .Where(r => double.IsFinite(r.Start) && double.IsFinite(r.End))
            .Select(r => new WatchRange(Math.Clamp(r.Start, 0, duration), Math.Clamp(r.End, 0, duration)))
            .Where(r => r.End - r.Start > 0.05)
            .OrderBy(r => r.Start)
            .ToList();

        var merged = new List<WatchRange>();
        foreach (var range in all)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End + MergeEpsilonSeconds)
            {
                if (range.End > merged[^1].End)
                    merged[^1] = merged[^1] with { End = range.End };
            }
            else
            {
                merged.Add(range);
            }
        }
        return merged;
    }
}
