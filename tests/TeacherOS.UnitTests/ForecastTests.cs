using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class ForecastRulesTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    private static Dictionary<Guid, TopicStanding> Standing(params (Guid Topic, decimal Score, int Count)[] rows) =>
        rows.ToDictionary(r => r.Topic, r => new TopicStanding(r.Score, r.Count));

    [Fact]
    public void Predicts_the_points_weighted_mastery_of_the_covered_questions()
    {
        var forecast = ForecastRules.Forecast(
            [new(A, 2), new(B, 1), new(null, 1), new(C, 1)],
            Standing((A, 100, 5), (B, 40, 5)), passPercent: 50);

        Assert.Equal(80m, forecast.PredictedPercent);          // (2×100 + 1×40) / 3
        Assert.Equal(0.6m, forecast.Coverage);                  // 3 of 5 points
        Assert.Equal(ForecastConfidence.Medium, forecast.Confidence);
        Assert.Equal(ForecastOutlook.OnTrack, forecast.Outlook);
        var review = Assert.Single(forecast.Review);            // A is already strong
        Assert.Equal((B, 0.6m), (review.TopicId, review.PointsAtStake));
        Assert.Equal([C], forecast.UnpractisedTopics);
    }

    [Theory]
    [InlineData(65, ForecastOutlook.OnTrack)]
    [InlineData(55, ForecastOutlook.Borderline)]
    [InlineData(50, ForecastOutlook.Borderline)]
    [InlineData(45, ForecastOutlook.AtRisk)]
    public void Outlook_is_measured_against_the_pass_mark(decimal score, ForecastOutlook expected)
    {
        Assert.Equal(expected, ForecastRules.Forecast([new(A, 1)], Standing((A, score, 5)), 50).Outlook);
    }

    [Fact]
    public void Confidence_needs_coverage_and_enough_results()
    {
        Assert.Equal(ForecastConfidence.High, ForecastRules.Forecast([new(A, 1)], Standing((A, 70, 3)), 50).Confidence);
        Assert.Equal(ForecastConfidence.Medium, ForecastRules.Forecast([new(A, 1)], Standing((A, 70, 2)), 50).Confidence);
        Assert.Equal(ForecastConfidence.Low, ForecastRules.Forecast([new(A, 1), new(null, 3)], Standing((A, 70, 9)), 50).Confidence);
    }

    [Fact]
    public void Nothing_covered_means_no_forecast()
    {
        var forecast = ForecastRules.Forecast([new(null, 2), new(A, 1)], Standing(), 50);
        Assert.Equal((null, 0m, ForecastConfidence.Low, (ForecastOutlook?)null),
            (forecast.PredictedPercent, forecast.Coverage, forecast.Confidence, forecast.Outlook));
        Assert.Equal([A], forecast.UnpractisedTopics);
    }

    [Fact]
    public void Review_ranks_topics_by_the_points_they_would_win_back()
    {
        var forecast = ForecastRules.Forecast(
            [new(A, 4), new(B, 1), new(C, 2)], Standing((A, 80, 3), (B, 0, 3), (C, 50, 3)), 50);
        // A: 4 × 0.2 = 0.8, B: 1 × 1 = 1, C: 2 × 0.5 = 1 → B and C tie at 1 (lower score first), then A.
        Assert.Equal([B, C, A], forecast.Review.Select(r => r.TopicId));
    }

    [Fact]
    public void Standings_only_see_results_from_before_the_forecast_moment()
    {
        var now = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var standings = ForecastRules.Standings([
            new MasteryEvidence(A, now.AddDays(-1), 0, 1, MasterySource.Exam),
            new MasteryEvidence(A, now, 1, 1, MasterySource.Exam),           // the exam itself: not before
            new MasteryEvidence(B, now.AddDays(1), 1, 1, MasterySource.Exam)], now);
        Assert.Equal((0m, 1), (standings[A].Score, standings[A].EvidenceCount));
        Assert.False(standings.ContainsKey(B));
    }
}

public class ExamForecastServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc) };
    private readonly Course _course;
    private readonly Group _saturday;
    private readonly Group _sunday;
    private readonly Student _ali;    // Saturday: weak on ratios
    private readonly Student _mona;   // Saturday: strong
    private readonly Student _omar;   // Sunday
    private readonly Topic _ratios;
    private readonly Topic _fractions;
    private readonly FakeCurrentUser _user;

    public ExamForecastServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = math.Id, Title = "Grade 7 Math" };
        _saturday = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Saturday" };
        _sunday = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Sunday" };
        _ali = NewStudent("Ali");
        _mona = NewStudent("Mona");
        _omar = NewStudent("Omar");
        _ratios = new Topic { TenantId = _tenantId, SubjectId = math.Id, Name = "Ratios" };
        _fractions = new Topic { TenantId = _tenantId, SubjectId = math.Id, Name = "Fractions" };
        _db.Context.AddRange(math, _course, _saturday, _sunday, _ali, _mona, _omar, _ratios, _fractions);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = _saturday.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _saturday.Id, StudentId = _mona.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _sunday.Id, StudentId = _omar.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        // Past results (a closed quiz 10 days ago): Ali 0/1 ratios, 1/1 fractions; Mona both right.
        var past = AddExam("Past quiz", null, AssessmentStatus.Closed, (_ratios, 1), (_fractions, 1));
        Attempt(past, _ali, _clock.UtcNow.AddDays(-10), 0, 1);
        Attempt(past, _mona, _clock.UtcNow.AddDays(-10), 1, 1);
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = Guid.NewGuid(), Roles = [RoleNames.Teacher] };
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string first) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = first, LastName = "Test", EnrollmentDateUtc = _clock.UtcNow
    };

    private Exam AddExam(string title, Group? group, AssessmentStatus status, params (Topic? Topic, decimal Points)[] questions)
    {
        var exam = new Exam
        {
            TenantId = _tenantId, CourseId = _course.Id, GroupId = group?.Id, Title = title, Status = status,
            AvailableToUtc = status == AssessmentStatus.Closed ? _clock.UtcNow.AddDays(-9) : _clock.UtcNow.AddDays(7)
        };
        var order = 0;
        foreach (var (topic, points) in questions)
            exam.Questions.Add(new ExamQuestion
            {
                ExamId = exam.Id, QuestionType = QuestionType.ShortAnswer, QuestionText = $"q{++order}", Points = points,
                SortOrder = order, TopicId = topic?.Id
            });
        _db.Context.Exams.Add(exam);
        _db.Context.SaveChanges();
        return exam;
    }

    private void Attempt(Exam exam, Student student, DateTime at, params decimal[] awarded)
    {
        var attempt = new ExamAttempt
        {
            TenantId = _tenantId, ExamId = exam.Id, StudentId = student.Id, StartedAtUtc = at, SubmittedAtUtc = at.AddMinutes(20),
            Status = AttemptStatus.Graded, TotalScore = awarded.Sum()
        };
        var questions = exam.Questions.OrderBy(q => q.SortOrder).ToList();
        for (var i = 0; i < awarded.Length; i++)
            attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = questions[i].Id, AwardedPoints = awarded[i] });
        _db.Context.ExamAttempts.Add(attempt);
        _db.Context.SaveChanges();
    }

    private ExamForecastService Service() => new(
        new MasteryService(_db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<RematchSet>(),
            _db.Repo<Topic>(), _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock),
        _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.Repo<GroupStudent>(), _db.Repo<Student>(), _db.Repo<Topic>(), _user, _clock);

    [Fact]
    public async Task Forecast_for_an_upcoming_exam_ranks_the_students_at_risk_first()
    {
        var exam = AddExam("Midterm", _saturday, AssessmentStatus.Published, (_ratios, 3), (_fractions, 1), (null, 1));

        var forecast = await Service().GetExamForecastAsync(exam.Id);

        Assert.Equal(0.8m, forecast.TaggedShare);
        Assert.Equal(["Ali Test", "Mona Test"], forecast.Students.Select(s => s.StudentName)); // Sunday's Omar is not in it
        var ali = forecast.Students[0];
        Assert.Equal((25m, ForecastOutlook.AtRisk), (ali.PredictedPercent!.Value, ali.Outlook!.Value)); // (3×0 + 1×100) / 4
        Assert.Equal("Ratios", Assert.Single(ali.Review).TopicName);
        Assert.Equal((1, 1, 0), (forecast.AtRiskCount, forecast.OnTrackCount, forecast.UnknownCount));
        Assert.Equal(62.5m, forecast.ClassAverage);
        Assert.Null(forecast.Accuracy);
    }

    [Fact]
    public async Task A_taken_exam_is_forecast_as_of_each_attempt_and_compared_with_the_result()
    {
        var exam = AddExam("Quiz 2", null, AssessmentStatus.Closed, (_ratios, 1), (_fractions, 1));
        Attempt(exam, _ali, _clock.UtcNow.AddDays(-2), 1, 1);   // forecast 50, scored 100
        Attempt(exam, _mona, _clock.UtcNow.AddDays(-2), 1, 1);  // forecast 100, scored 100

        var forecast = await Service().GetExamForecastAsync(exam.Id);

        var ali = forecast.Students.Single(s => s.StudentId == _ali.Id);
        // Ali's own full marks on this exam are not part of his forecast.
        Assert.Equal((50m, 100m), (ali.PredictedPercent!.Value, ali.ActualPercent!.Value));
        Assert.Equal(new ForecastAccuracyDto(2, 25m, 0.5m), forecast.Accuracy);
        Assert.Equal(ForecastOutlook.Borderline, ali.Outlook);
        Assert.Null(forecast.Students.Single(s => s.StudentId == _omar.Id).PredictedPercent); // no results at all
    }

    [Fact]
    public async Task Students_see_forecasts_only_for_published_exams_still_ahead_of_them()
    {
        var mine = AddExam("Midterm", _saturday, AssessmentStatus.Published, (_ratios, 1), (_fractions, 1));
        AddExam("Draft", _saturday, AssessmentStatus.Draft, (_ratios, 1));
        AddExam("Sunday only", _sunday, AssessmentStatus.Published, (_ratios, 1));
        AddExam("Untagged", null, AssessmentStatus.Published, (null, 1));
        var taken = AddExam("Already taken", null, AssessmentStatus.Published, (_ratios, 1));
        Attempt(taken, _ali, _clock.UtcNow.AddHours(-1), 0);

        _user.UserId = _ali.UserId;
        _user.Roles = [RoleNames.Student];
        var forecasts = await Service().GetMyForecastsAsync();

        var only = Assert.Single(forecasts);
        Assert.Equal((mine.Id, 50m, ForecastOutlook.Borderline), (only.ExamId, only.PredictedPercent, only.Outlook));
        Assert.Equal("Ratios", Assert.Single(only.Review).TopicName);
    }
}
