using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class ChildProgressServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc) };
    private readonly Student _ali;
    private readonly Parent _mother;
    private readonly Parent _stranger;
    private readonly Course _course;
    private readonly Group _group;
    private readonly Topic _ratios;
    private readonly Topic _fractions;
    private readonly FakeCurrentUser _user;

    public ChildProgressServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = math.Id, Title = "Grade 7 Math" };
        _group = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Saturday" };
        _ali = new Student { TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Ali", LastName = "Test", EnrollmentDateUtc = _clock.UtcNow };
        _mother = new Parent { TenantId = _tenantId, FirstName = "Hoda", LastName = "Test", UserId = Guid.NewGuid() };
        _stranger = new Parent { TenantId = _tenantId, FirstName = "Sara", LastName = "Other", UserId = Guid.NewGuid() };
        _ratios = new Topic { TenantId = _tenantId, SubjectId = math.Id, Name = "Ratios" };
        _fractions = new Topic { TenantId = _tenantId, SubjectId = math.Id, Name = "Fractions" };
        _db.Context.AddRange(math, _course, _group, _ali, _mother, _stranger, _ratios, _fractions,
            new StudentParent { TenantId = _tenantId, StudentId = _ali.Id, ParentId = _mother.Id },
            new GroupStudent { GroupId = _group.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        // A graded quiz: ratios wrong, fractions right.
        var quiz = Exam("Quiz", AssessmentStatus.Closed);
        var attempt = new ExamAttempt
        {
            TenantId = _tenantId, ExamId = quiz.Id, StudentId = _ali.Id, Status = AttemptStatus.Graded,
            StartedAtUtc = _clock.UtcNow.AddDays(-3), SubmittedAtUtc = _clock.UtcNow.AddDays(-3)
        };
        var questions = quiz.Questions.OrderBy(q => q.SortOrder).ToList();
        attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = questions[0].Id, AwardedPoints = 0 });
        attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = questions[1].Id, AwardedPoints = 1 });
        // One Rematch round this week, one last month.
        var thisWeek = new RematchSet
        {
            TenantId = _tenantId, StudentId = _ali.Id, CourseId = _course.Id, Status = RematchStatus.Completed,
            CreatedAtUtc = _clock.UtcNow.AddDays(-1), CompletedAtUtc = _clock.UtcNow.AddDays(-1), QuestionCount = 4, CorrectCount = 3
        };
        var lastMonth = new RematchSet
        {
            TenantId = _tenantId, StudentId = _ali.Id, CourseId = _course.Id, Status = RematchStatus.Completed,
            CreatedAtUtc = _clock.UtcNow.AddDays(-30), CompletedAtUtc = _clock.UtcNow.AddDays(-30), QuestionCount = 4, CorrectCount = 1
        };
        Exam("Midterm", AssessmentStatus.Published);
        _db.Context.AddRange(attempt, thisWeek, lastMonth,
            new ParentReport { TenantId = _tenantId, StudentId = _ali.Id, SentAtUtc = _clock.UtcNow.AddDays(-5), Language = "ar", Message = "…" });
        _db.Context.SaveChanges();

        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = _mother.UserId, Roles = [RoleNames.Parent] };
    }

    public void Dispose() => _db.Dispose();

    private Exam Exam(string title, AssessmentStatus status)
    {
        var exam = new Exam
        {
            TenantId = _tenantId, CourseId = _course.Id, GroupId = _group.Id, Title = title, Status = status,
            AvailableToUtc = status == AssessmentStatus.Closed ? _clock.UtcNow.AddDays(-2) : _clock.UtcNow.AddDays(5)
        };
        exam.Questions.Add(new ExamQuestion { ExamId = exam.Id, QuestionText = "r", QuestionType = QuestionType.ShortAnswer, Points = 1, SortOrder = 1, TopicId = _ratios.Id });
        exam.Questions.Add(new ExamQuestion { ExamId = exam.Id, QuestionText = "f", QuestionType = QuestionType.ShortAnswer, Points = 1, SortOrder = 2, TopicId = _fractions.Id });
        _db.Context.Exams.Add(exam);
        _db.Context.SaveChanges();
        return exam;
    }

    private ChildProgressService Service()
    {
        var mastery = new MasteryService(_db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<RematchSet>(),
            _db.Repo<Topic>(), _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock);
        var forecasts = new ExamForecastService(mastery, _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.Repo<GroupStudent>(),
            _db.Repo<Student>(), _db.Repo<Topic>(), _user, _clock);
        return new ChildProgressService(mastery, forecasts, _db.Repo<RematchSet>(), _db.Repo<ParentReport>(),
            _db.Repo<Parent>(), _db.Repo<StudentParent>(), _user, _clock);
    }

    [Fact]
    public async Task A_linked_parent_sees_topics_upcoming_forecasts_and_this_weeks_practice()
    {
        var progress = await Service().GetAsync(_ali.Id);

        Assert.Equal(2, progress.TopicCount);
        Assert.Equal("Fractions", Assert.Single(progress.Strong).TopicName);
        Assert.Equal("Ratios", Assert.Single(progress.NeedsPractice).TopicName);
        var midterm = Assert.Single(progress.UpcomingExams);
        Assert.Equal(("Midterm", 50m), (midterm.ExamTitle, midterm.PredictedPercent));
        Assert.Equal(new ChildPracticeDto(1, 3, 4, _clock.UtcNow.AddDays(-1)), progress.Practice);
        Assert.Equal(_clock.UtcNow.AddDays(-5), progress.LastReportSentAtUtc);
    }

    [Fact]
    public async Task Another_parent_cannot_see_the_child()
    {
        _user.UserId = _stranger.UserId;
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().GetAsync(_ali.Id));
    }
}
