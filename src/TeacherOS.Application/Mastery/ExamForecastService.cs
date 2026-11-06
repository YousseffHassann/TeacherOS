using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Mastery;

public sealed record ForecastReviewTopicDto(Guid TopicId, string TopicName, decimal Score, decimal PointsAtStake);

/// <param name="ActualPercent">The student's score on their first graded attempt, for exams
/// already taken; the forecast is then the one made as that attempt started.</param>
public sealed record StudentExamForecastDto(
    Guid StudentId, string StudentName, string? StudentNameAr,
    decimal? PredictedPercent, decimal Coverage, ForecastConfidence Confidence, ForecastOutlook? Outlook,
    IReadOnlyList<ForecastReviewTopicDto> Review, IReadOnlyList<string> UnpractisedTopics, decimal? ActualPercent);

/// <summary>How close past forecasts came, over the students who have both a forecast and a graded result.</summary>
public sealed record ForecastAccuracyDto(int StudentCount, decimal MeanAbsoluteError, decimal WithinTenShare);

/// <param name="TaggedShare">Share (0–1) of the exam's points on questions that carry a topic.</param>
/// <param name="ClassAverage">Mean predicted score over the students the forecast covers.</param>
public sealed record ExamForecastDto(
    Guid ExamId, string ExamTitle, decimal PassPercent, decimal MaxScore, decimal TaggedShare,
    decimal? ClassAverage, int OnTrackCount, int BorderlineCount, int AtRiskCount, int UnknownCount,
    ForecastAccuracyDto? Accuracy, IReadOnlyList<StudentExamForecastDto> Students);

/// <summary>A student's own forecast for an exam still ahead of them.</summary>
public sealed record MyExamForecastDto(
    Guid ExamId, string ExamTitle, string CourseTitle, DateTime? AvailableFromUtc, decimal PassPercent,
    decimal PredictedPercent, ForecastOutlook Outlook, ForecastConfidence Confidence,
    IReadOnlyList<ForecastReviewTopicDto> Review);

public interface IExamForecastService
{
    /// <summary>Staff: every student the exam is for, with their forecast (and, once taken, the actual result).</summary>
    Task<ExamForecastDto> GetExamForecastAsync(Guid examId, CancellationToken ct = default);
    /// <summary>Student: forecasts for the published exams still ahead of them.</summary>
    Task<IReadOnlyList<MyExamForecastDto>> GetMyForecastsAsync(CancellationToken ct = default);
    /// <summary>The same for any student; the caller decides who may see it (a linked parent).</summary>
    Task<IReadOnlyList<MyExamForecastDto>> GetUpcomingForecastsAsync(Guid studentId, CancellationToken ct = default);
}

/// <summary>
/// Reads the mastery map through an exam (see <see cref="ForecastRules"/>). For an exam a
/// student already sat, their forecast is computed as of the moment the attempt started, from
/// earlier results only, so the forecast-versus-actual comparison is honest: it is what the
/// teacher would have seen beforehand.
/// </summary>
public sealed class ExamForecastService(
    IMasteryService mastery,
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IRepository<Topic> topics,
    ICurrentUser currentUser,
    IClock clock) : IExamForecastService
{
    private const int MaxUpcoming = 5;

    private sealed record ExamShape(Guid Id, string Title, Guid CourseId, Guid? GroupId, decimal PassPercent, List<ForecastQuestion> Questions)
    {
        public decimal MaxScore => Questions.Sum(q => q.Points);
    }

    public async Task<ExamForecastDto> GetExamForecastAsync(Guid examId, CancellationToken ct = default)
    {
        var exam = await LoadExamAsync(examId, ct) ?? throw new NotFoundException(nameof(Exam), examId);
        var roster = await RosterAsync(exam, ct);
        var ids = roster.Select(s => s.Id).ToList();

        var firstAttempts = (await attempts.Query()
                .Where(a => a.ExamId == exam.Id && ids.Contains(a.StudentId))
                .Select(a => new { a.StudentId, a.StartedAtUtc, a.Status, a.TotalScore })
                .ToListAsync(ct))
            .GroupBy(a => a.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.StartedAtUtc).First());

        var evidence = (await mastery.GetEvidenceAsync(ids, ct)).ToLookup(e => e.StudentId, e => e.Evidence);
        var names = await TopicNamesAsync(exam, ct);
        var now = clock.UtcNow;
        var maxScore = exam.MaxScore;

        var rows = roster.Select(student =>
        {
            firstAttempts.TryGetValue(student.Id, out var attempt);
            var asOf = attempt?.StartedAtUtc ?? now;
            var forecast = ForecastRules.Forecast(exam.Questions, ForecastRules.Standings(evidence[student.Id], asOf), exam.PassPercent);
            decimal? actual = attempt is { Status: AttemptStatus.Graded, TotalScore: { } score } && maxScore > 0
                ? Math.Round(score * 100 / maxScore, 1)
                : null;
            return ToDto(student, forecast, names, actual);
        })
        .OrderBy(r => r.Outlook is null ? 4 : (int)r.Outlook!.Value)
        .ThenBy(r => r.PredictedPercent)
        .ThenBy(r => r.StudentName)
        .ToList();

        var predicted = rows.Where(r => r.PredictedPercent is not null).ToList();
        var compared = rows.Where(r => r.PredictedPercent is not null && r.ActualPercent is not null)
            .Select(r => Math.Abs(r.PredictedPercent!.Value - r.ActualPercent!.Value))
            .ToList();
        var tagged = exam.Questions.Where(q => q.Points > 0 && q.TopicId is not null).Sum(q => q.Points);

        return new ExamForecastDto(
            exam.Id, exam.Title, exam.PassPercent, maxScore,
            maxScore > 0 ? Math.Round(tagged / maxScore, 3) : 0,
            predicted.Count > 0 ? Math.Round(predicted.Average(r => r.PredictedPercent!.Value), 1) : null,
            rows.Count(r => r.Outlook == ForecastOutlook.OnTrack),
            rows.Count(r => r.Outlook == ForecastOutlook.Borderline),
            rows.Count(r => r.Outlook == ForecastOutlook.AtRisk),
            rows.Count(r => r.Outlook is null),
            compared.Count > 0
                ? new ForecastAccuracyDto(compared.Count, Math.Round(compared.Average(), 1),
                    Math.Round((decimal)compared.Count(e => e <= 10) / compared.Count, 3))
                : null,
            rows);
    }

    public async Task<IReadOnlyList<MyExamForecastDto>> GetMyForecastsAsync(CancellationToken ct = default)
    {
        var me = await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));
        return await GetUpcomingForecastsAsync(me.Id, ct);
    }

    public async Task<IReadOnlyList<MyExamForecastDto>> GetUpcomingForecastsAsync(Guid studentId, CancellationToken ct = default)
    {
        var me = await students.GetByIdAsync(studentId, ct) ?? throw new NotFoundException(nameof(Student), studentId);

        var scope = await enrollments.Query()
            .Where(e => e.StudentId == me.Id && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        var groupIds = scope.Select(s => s.GroupId).ToList();
        var courseIds = scope.Select(s => s.CourseId).Distinct().ToList();
        var now = clock.UtcNow;

        var upcoming = await exams.Query()
            .Where(e => e.Status == AssessmentStatus.Published
                        && (e.AvailableToUtc == null || e.AvailableToUtc > now)
                        && (e.GroupId == null ? courseIds.Contains(e.CourseId) : groupIds.Contains(e.GroupId.Value))
                        && !e.Attempts.Any(a => a.StudentId == me.Id)
                        && e.Questions.Any(q => q.TopicId != null))
            .OrderBy(e => e.AvailableFromUtc ?? e.CreatedAtUtc)
            .Take(MaxUpcoming)
            .Select(e => new
            {
                e.Id, e.Title, CourseTitle = e.Course!.Title, e.AvailableFromUtc, e.PassPercent,
                Questions = e.Questions.Select(q => new { q.TopicId, q.Points }).ToList()
            })
            .ToListAsync(ct);
        if (upcoming.Count == 0) return [];

        var standings = ForecastRules.Standings((await mastery.GetEvidenceAsync([me.Id], ct)).Select(e => e.Evidence), now);
        var topicIds = upcoming.SelectMany(e => e.Questions).Where(q => q.TopicId != null).Select(q => q.TopicId!.Value).Distinct().ToList();
        var names = await topics.Query().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var result = new List<MyExamForecastDto>();
        foreach (var e in upcoming)
        {
            var forecast = ForecastRules.Forecast(
                e.Questions.Select(q => new ForecastQuestion(q.TopicId, q.Points)).ToList(), standings, e.PassPercent);
            if (forecast is not { PredictedPercent: { } predicted, Outlook: { } outlook }) continue;
            result.Add(new MyExamForecastDto(
                e.Id, e.Title, e.CourseTitle, e.AvailableFromUtc, e.PassPercent, predicted, outlook, forecast.Confidence,
                Review(forecast, names)));
        }
        return result;
    }

    // -----------------------------------------------------------------------

    private static StudentExamForecastDto ToDto(Student student, StudentForecast forecast, IReadOnlyDictionary<Guid, string> names, decimal? actual) =>
        new(student.Id, student.FullName, string.IsNullOrWhiteSpace(student.FullNameAr) ? null : student.FullNameAr.Trim(),
            forecast.PredictedPercent, forecast.Coverage, forecast.Confidence, forecast.Outlook,
            Review(forecast, names),
            forecast.UnpractisedTopics.Where(names.ContainsKey).Select(t => names[t]).OrderBy(n => n).ToList(),
            actual);

    private static List<ForecastReviewTopicDto> Review(StudentForecast forecast, IReadOnlyDictionary<Guid, string> names) =>
        forecast.Review
            .Where(r => names.ContainsKey(r.TopicId))
            .Select(r => new ForecastReviewTopicDto(r.TopicId, names[r.TopicId], r.Score, r.PointsAtStake))
            .ToList();

    private async Task<ExamShape?> LoadExamAsync(Guid examId, CancellationToken ct)
    {
        var exam = await exams.Query()
            .Where(e => e.Id == examId)
            .Select(e => new
            {
                e.Id, e.Title, e.CourseId, e.GroupId, e.PassPercent,
                Questions = e.Questions.Select(q => new { q.TopicId, q.Points }).ToList()
            })
            .FirstOrDefaultAsync(ct);
        return exam is null
            ? null
            : new ExamShape(exam.Id, exam.Title, exam.CourseId, exam.GroupId, exam.PassPercent,
                exam.Questions.Select(q => new ForecastQuestion(q.TopicId, q.Points)).ToList());
    }

    /// <summary>The students the exam is for: its group, or every group of its course.</summary>
    private async Task<List<Student>> RosterAsync(ExamShape exam, CancellationToken ct)
    {
        var query = enrollments.Query().Where(e => e.Status == GroupStudentStatus.Active);
        query = exam.GroupId is { } groupId
            ? query.Where(e => e.GroupId == groupId)
            : query.Where(e => e.Group!.CourseId == exam.CourseId);
        var ids = await query.Select(e => e.StudentId).Distinct().ToListAsync(ct);
        return await students.Query().Where(s => ids.Contains(s.Id)).ToListAsync(ct);
    }

    private async Task<Dictionary<Guid, string>> TopicNamesAsync(ExamShape exam, CancellationToken ct)
    {
        var ids = exam.Questions.Where(q => q.TopicId != null).Select(q => q.TopicId!.Value).Distinct().ToList();
        if (ids.Count == 0) return new();
        return await topics.Query().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
    }
}
