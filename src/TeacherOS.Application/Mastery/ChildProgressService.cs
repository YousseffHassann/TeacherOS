using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Mastery;

/// <summary>The child's Rematch practice over the last 7 days.</summary>
public sealed record ChildPracticeDto(int Rounds, int Correct, int Questions, DateTime? LastRoundAtUtc);

/// <summary>
/// What a parent sees of one child's learning: the same topic picks as the weekly report
/// (with "improved" over the last 30 days), forecasts for exams ahead, and recent practice.
/// </summary>
public sealed record ChildProgressDto(
    Guid StudentId, int TopicCount,
    IReadOnlyList<TopicMasteryDto> Strong, IReadOnlyList<TopicMasteryDto> Improved, IReadOnlyList<TopicMasteryDto> NeedsPractice,
    IReadOnlyList<MyExamForecastDto> UpcomingExams, ChildPracticeDto Practice, DateTime? LastReportSentAtUtc);

public interface IChildProgressService
{
    /// <summary>Parent: one of their own children's progress.</summary>
    Task<ChildProgressDto> GetAsync(Guid studentId, CancellationToken ct = default);
}

public sealed class ChildProgressService(
    IMasteryService mastery,
    IExamForecastService forecasts,
    IRepository<RematchSet> rematchSets,
    IRepository<ParentReport> reports,
    IRepository<Parent> parents,
    IRepository<StudentParent> studentParents,
    ICurrentUser currentUser,
    IClock clock) : IChildProgressService
{
    private const int PerGroup = 3;

    public async Task<ChildProgressDto> GetAsync(Guid studentId, CancellationToken ct = default)
    {
        // Only a parent linked to this child; anyone else gets the same answer as for a stranger.
        var linked = await studentParents.Query()
            .Where(l => l.StudentId == studentId)
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => p.UserId)
            .AnyAsync(userId => userId != null && userId == currentUser.UserId, ct);
        if (!linked) throw new ForbiddenAccessException();

        var map = await mastery.GetStudentAsync(studentId, null, ct);
        var (strong, improved, needs) = ParentReportComposer.Highlights(map.Topics, PerGroup);

        var weekAgo = clock.UtcNow - ParentReportComposer.Week;
        var rounds = await rematchSets.Query()
            .Where(s => s.StudentId == studentId && s.Status == RematchStatus.Completed && s.CompletedAtUtc >= weekAgo)
            .Select(s => new { s.CorrectCount, s.QuestionCount, s.CompletedAtUtc })
            .ToListAsync(ct);
        var lastReport = await reports.Query()
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.SentAtUtc)
            .Select(r => (DateTime?)r.SentAtUtc)
            .FirstOrDefaultAsync(ct);

        return new ChildProgressDto(
            studentId, map.Topics.Count, strong, improved, needs,
            await forecasts.GetUpcomingForecastsAsync(studentId, ct),
            new ChildPracticeDto(rounds.Count, rounds.Sum(r => r.CorrectCount), rounds.Sum(r => r.QuestionCount),
                rounds.Max(r => r.CompletedAtUtc)),
            lastReport);
    }
}
