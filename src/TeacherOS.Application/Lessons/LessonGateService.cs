using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public enum LessonGateKind
{
    /// <summary>An earlier lesson's quiz has not been passed.</summary>
    Quiz = 1,
    /// <summary>An earlier lesson's videos have not all been watched.</summary>
    Videos = 2
}

/// <summary>What keeps a lesson locked for one student: an unpassed quiz or unwatched videos.</summary>
public sealed record LessonGateDto(
    LessonGateKind Kind,
    Guid? ExamId,
    string? ExamTitle,
    Guid GateLessonId,
    string GateLessonTitle);

public interface ILessonGateService
{
    /// <summary>
    /// Lessons the student cannot open yet, keyed by lesson id, each with the gate that
    /// unlocks it. A lesson is locked while an earlier lesson (by lesson date, then
    /// creation order) has a published quiz the student has not passed, or videos the
    /// student has not fully watched.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, LessonGateDto>> GetLockedLessonsAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Throws <see cref="ForbiddenAccessException"/> when the lesson sits behind an unpassed quiz or unwatched videos.</summary>
    Task EnsureNotLockedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default);

    /// <summary>The subset of <paramref name="lessonIds"/> that has videos the student has not fully watched.</summary>
    Task<IReadOnlyCollection<Guid>> GetLessonsWithUnwatchedVideosAsync(
        Guid studentId, IReadOnlyCollection<Guid> lessonIds, CancellationToken ct = default);

    /// <summary>
    /// Throws <see cref="ForbiddenAccessException"/> while the lesson has unwatched videos.
    /// Guards starting the lesson's own quiz: watching comes before being tested.
    /// </summary>
    Task EnsureLessonVideosWatchedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default);
}

/// <summary>
/// Lesson progression gate, built from two signals:
/// 1. Quizzes — an exam linked to a lesson is that lesson's quiz; until the student earns
///    <see cref="Exam.PassPercent"/> of its points, every later lesson of the same course
///    stays locked. Rules that keep the gate passable:
///    - Only Published quizzes with at least one question gate.
///    - A quiz whose availability window has closed stops gating — a missed deadline must
///      never lock the rest of the course forever (retakes are also allowed after a fail).
///    - The quiz's own lesson never locks itself, so the student can study its material.
/// 2. Videos — a lesson whose video resources are not all fully watched locks every later
///    lesson of the same course, and its own quiz cannot be started. The lesson itself
///    stays open (the student must be able to watch), and only real Video uploads gate —
///    links, PDFs and images never do.
/// When one lesson gates through both signals, the videos gate is reported: watching
/// comes before being tested.
/// </summary>
public sealed class LessonGateService(
    IRepository<GroupStudent> enrollments,
    IRepository<Lesson> lessons,
    IRepository<LessonResource> resources,
    IRepository<LessonResourceWatch> watches,
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IClock clock) : ILessonGateService
{
    private static readonly IReadOnlyDictionary<Guid, LessonGateDto> Empty = new Dictionary<Guid, LessonGateDto>();

    private sealed record Gate(
        LessonGateKind Kind, Guid? ExamId, string? ExamTitle,
        Guid LessonId, string LessonTitle, Guid CourseId,
        DateTime SortKey, DateTime CreatedAtUtc);

    public async Task<IReadOnlyDictionary<Guid, LessonGateDto>> GetLockedLessonsAsync(Guid studentId, CancellationToken ct = default)
    {
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        if (scope.Count == 0) return Empty;
        var groupIds = scope.Select(s => s.GroupId).ToHashSet();
        var courseIds = scope.Select(s => s.CourseId).ToHashSet();

        // A lesson sold on its own is a course of its own: it is never gated and never gates.
        var candidates = await lessons.Query()
            .Where(l => l.IsPublished && l.AccessMode == LessonAccessMode.Groups)
            .Where(LessonAudience.ReachesGroups(groupIds, courseIds))
            .Select(l => new { l.Id, l.CourseId, l.Title, SortKey = l.LessonDateUtc ?? l.CreatedAtUtc, l.CreatedAtUtc })
            .ToListAsync(ct);
        if (candidates.Count == 0) return Empty;

        var gates = new List<Gate>();

        var unwatched = await GetLessonsWithUnwatchedVideosAsync(
            studentId, candidates.Select(c => c.Id).ToList(), ct);
        gates.AddRange(candidates
            .Where(c => unwatched.Contains(c.Id))
            .Select(c => new Gate(
                LessonGateKind.Videos, null, null,
                c.Id, c.Title, c.CourseId, c.SortKey, c.CreatedAtUtc)));

        gates.AddRange(await GetUnpassedQuizGatesAsync(studentId, groupIds, courseIds, ct));
        if (gates.Count == 0) return Empty;

        var locked = new Dictionary<Guid, LessonGateDto>();
        foreach (var lesson in candidates)
        {
            // The earliest open gate before this lesson is the one shown as its unlock.
            // When one lesson gates both ways (unwatched videos AND an unpassed quiz),
            // the videos gate is shown: watching comes before being tested.
            var gate = gates
                .Where(g => g.CourseId == lesson.CourseId &&
                    IsBefore(g.SortKey, g.CreatedAtUtc, g.LessonId, lesson.SortKey, lesson.CreatedAtUtc, lesson.Id))
                .OrderBy(g => g.SortKey).ThenBy(g => g.CreatedAtUtc)
                .ThenBy(g => g.Kind == LessonGateKind.Videos ? 0 : 1)
                .FirstOrDefault();
            if (gate is not null)
                locked[lesson.Id] = new LessonGateDto(gate.Kind, gate.ExamId, gate.ExamTitle, gate.LessonId, gate.LessonTitle);
        }
        return locked;
    }

    public async Task EnsureNotLockedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default)
    {
        var locked = await GetLockedLessonsAsync(studentId, ct);
        if (!locked.TryGetValue(lessonId, out var gate)) return;
        throw new ForbiddenAccessException(gate.Kind == LessonGateKind.Quiz
            ? ValidationMessages.L(
                $"This lesson unlocks after you pass the quiz \"{gate.ExamTitle}\".",
                $"هذا الدرس يُفتح بعد اجتياز اختبار «{gate.ExamTitle}».")
            : ValidationMessages.L(
                $"This lesson unlocks after you watch the videos of \"{gate.GateLessonTitle}\".",
                $"هذا الدرس يُفتح بعد مشاهدة فيديوهات درس «{gate.GateLessonTitle}»."));
    }

    public async Task<IReadOnlyCollection<Guid>> GetLessonsWithUnwatchedVideosAsync(
        Guid studentId, IReadOnlyCollection<Guid> lessonIds, CancellationToken ct = default)
    {
        if (lessonIds.Count == 0) return [];

        var videos = await resources.Query()
            .Where(r => r.ResourceType == LessonResourceType.Video && lessonIds.Contains(r.LessonId))
            .Select(r => new { r.LessonId, r.Id })
            .ToListAsync(ct);
        if (videos.Count == 0) return [];

        var videoIds = videos.Select(v => v.Id).ToList();
        var completed = (await watches.Query()
            .Where(w => w.StudentId == studentId && w.CompletedAtUtc != null && videoIds.Contains(w.LessonResourceId))
            .Select(w => w.LessonResourceId)
            .ToListAsync(ct))
            .ToHashSet();

        return videos
            .Where(v => !completed.Contains(v.Id))
            .Select(v => v.LessonId)
            .Distinct()
            .ToList();
    }

    public async Task EnsureLessonVideosWatchedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default)
    {
        var unwatched = await GetLessonsWithUnwatchedVideosAsync(studentId, [lessonId], ct);
        if (unwatched.Count > 0)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Watch all of the lesson's videos before taking its quiz.",
                "شاهد جميع فيديوهات الدرس قبل بدء اختباره."));
    }

    private async Task<List<Gate>> GetUnpassedQuizGatesAsync(
        Guid studentId, HashSet<Guid> groupIds, HashSet<Guid> courseIds, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var quizzes = await exams.Query()
            .Where(e => e.LessonId != null &&
                e.Lesson != null && // a (soft-)deleted lesson takes its gate with it
                e.Lesson.AccessMode == LessonAccessMode.Groups && // a sold lesson never gates the course
                e.Status == AssessmentStatus.Published &&
                (e.AvailableToUtc == null || e.AvailableToUtc > now) &&
                (e.GroupId == null ? courseIds.Contains(e.CourseId) : groupIds.Contains(e.GroupId.Value)) &&
                e.Questions.Any())
            .Select(e => new
            {
                e.Id, e.Title, e.PassPercent, e.CourseId,
                LessonId = e.LessonId!.Value,
                LessonTitle = e.Lesson!.Title,
                SortKey = e.Lesson.LessonDateUtc ?? e.Lesson.CreatedAtUtc,
                CreatedAtUtc = e.Lesson.CreatedAtUtc,
                MaxScore = e.Questions.Sum(q => q.Points)
            })
            .ToListAsync(ct);
        if (quizzes.Count == 0) return [];

        var quizIds = quizzes.Select(g => g.Id).ToList();
        var bestScores = await attempts.Query()
            .Where(a => a.StudentId == studentId &&
                quizIds.Contains(a.ExamId) &&
                a.Status == AttemptStatus.Graded)
            .GroupBy(a => a.ExamId)
            .Select(g => new { ExamId = g.Key, Best = g.Max(a => a.TotalScore) })
            .ToDictionaryAsync(x => x.ExamId, x => x.Best ?? 0, ct);

        return quizzes
            .Where(g => g.MaxScore > 0 && // a quiz without points cannot gate
                !(bestScores.TryGetValue(g.Id, out var best) && Exam.IsPassing(g.PassPercent, best, g.MaxScore)))
            .Select(g => new Gate(
                LessonGateKind.Quiz, g.Id, g.Title,
                g.LessonId, g.LessonTitle, g.CourseId, g.SortKey, g.CreatedAtUtc))
            .ToList();
    }

    /// <summary>Stable lesson order: lesson date, then creation time, then id as a final tiebreak.</summary>
    private static bool IsBefore(
        DateTime aKey, DateTime aCreated, Guid aId,
        DateTime bKey, DateTime bCreated, Guid bId) =>
        aKey != bKey ? aKey < bKey
        : aCreated != bCreated ? aCreated < bCreated
        : aId.CompareTo(bId) < 0;
}
