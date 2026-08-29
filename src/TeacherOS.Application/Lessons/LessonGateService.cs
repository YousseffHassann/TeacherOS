using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

/// <summary>The quiz that keeps a lesson locked for one student.</summary>
public sealed record LessonGateDto(Guid ExamId, string ExamTitle, Guid GateLessonId, string GateLessonTitle);

public interface ILessonGateService
{
    /// <summary>
    /// Lessons the student cannot open yet, keyed by lesson id, each with the quiz that
    /// unlocks it. A lesson is locked while an earlier lesson (by lesson date, then
    /// creation order) has a published quiz the student has not passed.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, LessonGateDto>> GetLockedLessonsAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Throws <see cref="ForbiddenAccessException"/> when the lesson sits behind an unpassed quiz.</summary>
    Task EnsureNotQuizLockedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default);
}

/// <summary>
/// Lesson progression gate. An exam linked to a lesson is that lesson's quiz; until the
/// student earns <see cref="Exam.PassPercent"/> of its points, every later lesson of the
/// same course stays locked. Rules that keep the gate passable:
/// - Only Published quizzes with at least one question gate.
/// - A quiz whose availability window has closed stops gating — a missed deadline must
///   never lock the rest of the course forever (retakes are also allowed after a fail).
/// - The quiz's own lesson never locks itself, so the student can study its material.
/// </summary>
public sealed class LessonGateService(
    IRepository<GroupStudent> enrollments,
    IRepository<Lesson> lessons,
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IClock clock) : ILessonGateService
{
    private static readonly IReadOnlyDictionary<Guid, LessonGateDto> Empty = new Dictionary<Guid, LessonGateDto>();

    public async Task<IReadOnlyDictionary<Guid, LessonGateDto>> GetLockedLessonsAsync(Guid studentId, CancellationToken ct = default)
    {
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        if (scope.Count == 0) return Empty;
        var groupIds = scope.Select(s => s.GroupId).ToHashSet();
        var courseIds = scope.Select(s => s.CourseId).ToHashSet();

        var now = clock.UtcNow;
        var gates = await exams.Query()
            .Where(e => e.LessonId != null &&
                e.Lesson != null && // a (soft-)deleted lesson takes its gate with it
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
        if (gates.Count == 0) return Empty;

        var gateExamIds = gates.Select(g => g.Id).ToList();
        var bestScores = await attempts.Query()
            .Where(a => a.StudentId == studentId &&
                gateExamIds.Contains(a.ExamId) &&
                a.Status == AttemptStatus.Graded)
            .GroupBy(a => a.ExamId)
            .Select(g => new { ExamId = g.Key, Best = g.Max(a => a.TotalScore) })
            .ToDictionaryAsync(x => x.ExamId, x => x.Best ?? 0, ct);

        var unpassed = gates
            .Where(g => g.MaxScore > 0 &&
                !(bestScores.TryGetValue(g.Id, out var best) && best * 100 >= g.PassPercent * g.MaxScore))
            .ToList();
        if (unpassed.Count == 0) return Empty;

        var candidates = await lessons.Query()
            .Where(l => l.IsPublished &&
                (l.Sessions.Any(s => groupIds.Contains(s.GroupId)) ||
                 (l.GroupId == null && !l.Sessions.Any() && courseIds.Contains(l.CourseId)) ||
                 (l.GroupId != null && !l.Sessions.Any() && groupIds.Contains(l.GroupId.Value))))
            .Select(l => new { l.Id, l.CourseId, SortKey = l.LessonDateUtc ?? l.CreatedAtUtc, l.CreatedAtUtc })
            .ToListAsync(ct);

        var locked = new Dictionary<Guid, LessonGateDto>();
        foreach (var lesson in candidates)
        {
            // The earliest unpassed quiz before this lesson is the one shown as its unlock.
            var gate = unpassed
                .Where(g => g.CourseId == lesson.CourseId &&
                    IsBefore(g.SortKey, g.CreatedAtUtc, g.LessonId, lesson.SortKey, lesson.CreatedAtUtc, lesson.Id))
                .OrderBy(g => g.SortKey).ThenBy(g => g.CreatedAtUtc)
                .FirstOrDefault();
            if (gate is not null)
                locked[lesson.Id] = new LessonGateDto(gate.Id, gate.Title, gate.LessonId, gate.LessonTitle);
        }
        return locked;
    }

    public async Task EnsureNotQuizLockedAsync(Guid studentId, Guid lessonId, CancellationToken ct = default)
    {
        var locked = await GetLockedLessonsAsync(studentId, ct);
        if (locked.TryGetValue(lessonId, out var gate))
            throw new ForbiddenAccessException(ValidationMessages.L(
                $"This lesson unlocks after you pass the quiz \"{gate.ExamTitle}\".",
                $"هذا الدرس يُفتح بعد اجتياز اختبار «{gate.ExamTitle}»."));
    }

    /// <summary>Stable lesson order: lesson date, then creation time, then id as a final tiebreak.</summary>
    private static bool IsBefore(
        DateTime aKey, DateTime aCreated, Guid aId,
        DateTime bKey, DateTime bCreated, Guid bId) =>
        aKey != bKey ? aKey < bKey
        : aCreated != bCreated ? aCreated < bCreated
        : aId.CompareTo(bId) < 0;
}
