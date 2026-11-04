using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Mastery;

/// <param name="Score">0–100: the recency-weighted share of the points earned on this topic.</param>
/// <param name="Trend">Points gained (or lost) over the last 30 days; null without older results.</param>
public sealed record TopicMasteryDto(
    Guid TopicId, string TopicName, decimal Score, MasteryLevel Level,
    int EvidenceCount, decimal? Trend, DateTime LastEvidenceUtc);

/// <summary>A student's topics, weakest first.</summary>
public sealed record StudentMasteryDto(
    Guid StudentId, string StudentName, string? StudentNameAr, IReadOnlyList<TopicMasteryDto> Topics);

/// <summary>A heatmap column: how the group stands on one topic.</summary>
public sealed record GroupTopicSummaryDto(
    Guid TopicId, string TopicName, decimal AverageScore, int AssessedCount, int WeakCount, int ShakyCount);

public sealed record GroupMasteryCellDto(Guid TopicId, decimal Score, MasteryLevel Level, int EvidenceCount);

/// <summary>A heatmap row. Cells exist only for topics the student has results on.</summary>
public sealed record GroupMasteryStudentDto(
    Guid StudentId, string StudentName, string? StudentNameAr, IReadOnlyList<GroupMasteryCellDto> Cells);

/// <summary>The group × topic heatmap; topics weakest first, so what to re-teach leads.</summary>
public sealed record GroupMasteryDto(
    Guid GroupId, string GroupName, Guid CourseId, string CourseTitle,
    IReadOnlyList<GroupTopicSummaryDto> Topics, IReadOnlyList<GroupMasteryStudentDto> Students);

public interface IMasteryService
{
    /// <summary>One student's topics, optionally limited to the work of one course.</summary>
    Task<StudentMasteryDto> GetStudentAsync(Guid studentId, Guid? courseId, CancellationToken ct = default);

    /// <summary>The same, with each topic's trend measured over <paramref name="trendWindow"/>
    /// instead of 30 days (the weekly parent report looks at the last 7).</summary>
    Task<StudentMasteryDto> GetStudentAsync(Guid studentId, Guid? courseId, TimeSpan trendWindow, CancellationToken ct = default);

    /// <summary>Every active member of the group against every topic of the group's course work.</summary>
    Task<GroupMasteryDto> GetGroupAsync(Guid groupId, CancellationToken ct = default);

    /// <summary>Every graded, topic-tagged result of these students in any course, for callers
    /// that score as of an earlier moment (the exam forecast and its accuracy check).</summary>
    Task<IReadOnlyList<StudentEvidenceDto>> GetEvidenceAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}

public sealed record StudentEvidenceDto(Guid StudentId, MasteryEvidence Evidence);

/// <summary>
/// Read side of the mastery map. Every call works the scores out from the graded answers
/// (exam answers, assignment scores, Arena answers) whose question carries a topic, the way
/// <c>XpService</c> works the league out from its ledger: nothing is stored, so a regrade,
/// a retagged question or a deleted game shows up on the next read.
/// </summary>
public sealed class MasteryService(
    IRepository<ExamAttempt> attempts,
    IRepository<Assignment> assignments,
    IRepository<ArenaPlayer> arenaPlayers,
    IRepository<Domain.Practice.RematchSet> rematchSets,
    IRepository<Topic> topics,
    IRepository<Student> students,
    IRepository<Group> groups,
    IRepository<GroupStudent> enrollments,
    IClock clock) : IMasteryService
{
    private sealed record StudentEvidence(Guid StudentId, MasteryEvidence Evidence);

    public Task<StudentMasteryDto> GetStudentAsync(Guid studentId, Guid? courseId, CancellationToken ct = default) =>
        GetStudentAsync(studentId, courseId, MasteryRules.TrendWindow, ct);

    public async Task<StudentMasteryDto> GetStudentAsync(Guid studentId, Guid? courseId, TimeSpan trendWindow, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);

        var evidence = await LoadEvidenceAsync([studentId], courseId, ct);
        var names = await TopicNamesAsync(evidence, ct);
        var now = clock.UtcNow;

        var rows = evidence
            .Where(e => names.ContainsKey(e.Evidence.TopicId))
            .GroupBy(e => e.Evidence.TopicId)
            .Select(g => Summarize(g.Key, names[g.Key], g.Select(x => x.Evidence).ToList(), now, trendWindow))
            .Where(t => t is not null)
            .Cast<TopicMasteryDto>()
            .OrderBy(t => t.Score).ThenBy(t => t.TopicName)
            .ToList();

        return new StudentMasteryDto(student.Id, student.FullName, ArName(student.FullNameAr), rows);
    }

    public async Task<GroupMasteryDto> GetGroupAsync(Guid groupId, CancellationToken ct = default)
    {
        var group = await groups.Query()
            .Where(g => g.Id == groupId)
            .Select(g => new { g.Id, g.Name, g.CourseId, CourseTitle = g.Course!.Title })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Group), groupId);

        var members = await enrollments.Query()
            .Where(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.StudentId, e.Student!.FirstName, e.Student.LastName, e.Student.FirstNameAr, e.Student.LastNameAr })
            .ToListAsync(ct);
        var memberIds = members.Select(m => m.StudentId).ToList();

        // Only this course's work: a student's results in another course of the same subject
        // belong to that course's heatmap.
        var evidence = await LoadEvidenceAsync(memberIds, group.CourseId, ct);
        var names = await TopicNamesAsync(evidence, ct);
        var now = clock.UtcNow;

        var cells = evidence
            .Where(e => names.ContainsKey(e.Evidence.TopicId))
            .GroupBy(e => (e.StudentId, e.Evidence.TopicId))
            .Select(g =>
            {
                var items = g.Select(x => x.Evidence).ToList();
                var score = MasteryRules.Score(items, now);
                return score is { } s
                    ? new { g.Key.StudentId, Cell = new GroupMasteryCellDto(g.Key.TopicId, s, MasteryRules.Level(s, items.Count), items.Count) }
                    : null;
            })
            .Where(c => c is not null)
            .Select(c => c!)
            .ToList();

        var topicSummaries = cells
            .GroupBy(c => c.Cell.TopicId)
            .Select(g => new GroupTopicSummaryDto(
                g.Key, names[g.Key],
                Math.Round(g.Average(c => c.Cell.Score), 1),
                g.Count(),
                g.Count(c => c.Cell.Level == MasteryLevel.Weak),
                g.Count(c => c.Cell.Level == MasteryLevel.Shaky)))
            .OrderBy(t => t.AverageScore).ThenBy(t => t.TopicName)
            .ToList();

        var byStudent = cells.ToLookup(c => c.StudentId, c => c.Cell);
        var rows = members
            .OrderBy(m => m.FirstName).ThenBy(m => m.LastName)
            .Select(m => new GroupMasteryStudentDto(
                m.StudentId, $"{m.FirstName} {m.LastName}", ArName($"{m.FirstNameAr} {m.LastNameAr}"),
                byStudent[m.StudentId].ToList()))
            .ToList();

        return new GroupMasteryDto(group.Id, group.Name, group.CourseId, group.CourseTitle, topicSummaries, rows);
    }

    public async Task<IReadOnlyList<StudentEvidenceDto>> GetEvidenceAsync(
        IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) =>
        (await LoadEvidenceAsync(studentIds, null, ct)).Select(e => new StudentEvidenceDto(e.StudentId, e.Evidence)).ToList();

    private static TopicMasteryDto? Summarize(
        Guid topicId, string name, IReadOnlyCollection<MasteryEvidence> items, DateTime now, TimeSpan trendWindow)
    {
        if (MasteryRules.Score(items, now) is not { } score) return null;
        return new TopicMasteryDto(
            topicId, name, score, MasteryRules.Level(score, items.Count), items.Count,
            MasteryRules.Trend(items, now, trendWindow), items.Max(e => e.AtUtc));
    }

    /// <summary>Every graded, topic-tagged result of these students, optionally within one course.</summary>
    private async Task<List<StudentEvidence>> LoadEvidenceAsync(
        IReadOnlyCollection<Guid> studentIds, Guid? courseId, CancellationToken ct)
    {
        var result = new List<StudentEvidence>();
        if (studentIds.Count == 0) return result;
        var ids = studentIds.ToList();

        // Exams: every scored answer of a submitted attempt. Retakes count too, so a student
        // who fixed a gap on the second try reads as improving.
        var attemptQuery = attempts.Query()
            .Where(a => ids.Contains(a.StudentId) && a.Status != AttemptStatus.InProgress);
        if (courseId is { } examCourse) attemptQuery = attemptQuery.Where(a => a.Exam!.CourseId == examCourse);
        var examRows = await attemptQuery
            .SelectMany(a => a.Answers
                .Where(x => x.AwardedPoints != null && x.Question!.TopicId != null)
                .Select(x => new
                {
                    a.StudentId,
                    TopicId = x.Question!.TopicId!.Value,
                    At = a.SubmittedAtUtc ?? a.StartedAtUtc,
                    Earned = x.AwardedPoints!.Value,
                    Possible = x.Question.Points
                }))
            .ToListAsync(ct);
        foreach (var r in examRows)
            if (MasteryRules.Fraction(r.Earned, r.Possible) is { } f)
                result.Add(new(r.StudentId, new(r.TopicId, r.At, f, MasteryRules.ExamQuestionWeight, MasterySource.Exam)));

        // Assignments: the graded score of a topic-tagged assignment.
        var assignmentQuery = assignments.Query().Where(a => a.TopicId != null);
        if (courseId is { } assignmentCourse) assignmentQuery = assignmentQuery.Where(a => a.CourseId == assignmentCourse);
        var assignmentRows = await assignmentQuery
            .SelectMany(a => a.Submissions
                .Where(s => s.Score != null && ids.Contains(s.StudentId))
                .Select(s => new
                {
                    s.StudentId,
                    TopicId = a.TopicId!.Value,
                    At = s.GradedAtUtc ?? s.SubmittedAtUtc,
                    Earned = s.Score!.Value,
                    Possible = a.MaxScore
                }))
            .ToListAsync(ct);
        foreach (var r in assignmentRows)
            if (MasteryRules.Fraction(r.Earned, r.Possible) is { } f)
                result.Add(new(r.StudentId, new(r.TopicId, r.At, f, MasteryRules.AssignmentWeight, MasterySource.Assignment)));

        // Arena: right or wrong, whatever the speed. A deleted game no longer counts.
        var playerQuery = arenaPlayers.Query().Where(p => ids.Contains(p.StudentId) && !p.Arena!.IsDeleted);
        if (courseId is { } arenaCourse) playerQuery = playerQuery.Where(p => p.Arena!.CourseId == arenaCourse);
        var arenaRows = await playerQuery
            .SelectMany(p => p.Answers
                .Where(x => x.Question!.TopicId != null)
                .Select(x => new { p.StudentId, TopicId = x.Question!.TopicId!.Value, At = x.AnsweredAtUtc, x.IsCorrect }))
            .ToListAsync(ct);
        foreach (var r in arenaRows)
            result.Add(new(r.StudentId, new(r.TopicId, r.At, r.IsCorrect ? 1m : 0m, MasteryRules.ArenaAnswerWeight, MasterySource.Arena)));

        // Rematch: every answered practice question, open rounds included.
        var rematchQuery = rematchSets.Query().Where(s => ids.Contains(s.StudentId));
        if (courseId is { } rematchCourse) rematchQuery = rematchQuery.Where(s => s.CourseId == rematchCourse);
        var rematchRows = await rematchQuery
            .SelectMany(s => s.Questions
                .Where(q => q.IsCorrect != null && q.AnsweredAtUtc != null)
                .Select(q => new { s.StudentId, q.TopicId, At = q.AnsweredAtUtc!.Value, IsCorrect = q.IsCorrect!.Value }))
            .ToListAsync(ct);
        foreach (var r in rematchRows)
            result.Add(new(r.StudentId, new(r.TopicId, r.At, r.IsCorrect ? 1m : 0m, MasteryRules.RematchAnswerWeight, MasterySource.Rematch)));

        return result;
    }

    /// <summary>Names of the topics in the evidence. A topic the query no longer sees (another
    /// tenant's, or soft-deleted) drops out of the map with its evidence.</summary>
    private async Task<Dictionary<Guid, string>> TopicNamesAsync(List<StudentEvidence> evidence, CancellationToken ct)
    {
        var ids = evidence.Select(e => e.Evidence.TopicId).Distinct().ToList();
        if (ids.Count == 0) return new();
        return await topics.Query()
            .Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);
    }

    private static string? ArName(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
