using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class TopicNamesTests
{
    [Theory]
    [InlineData("Ratio", "Ratios", true)]
    [InlineData("Simple equations", " simple  Equation ", true)]
    [InlineData("النسبة", "نسبة", true)]
    [InlineData("الأحماض", "الاحماض", true)]
    [InlineData("المعادلة", "المعادله", true)]
    [InlineData("Photosynthesis", "Photosynthesys", true)]   // one typo
    [InlineData("Ratios", "Rates", false)]                   // short words need an exact key
    [InlineData("Algebra", "Geometry", false)]
    [InlineData("Glass", "Glasses", true)]
    public void Spots_names_that_are_likely_the_same_topic(string a, string b, bool expected)
    {
        Assert.Equal(expected, TopicNames.LikelySame(a, b));
    }
}

public class TopicAdminServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc) };
    private readonly Subject _math;
    private readonly Subject _physics;
    private readonly Course _course;
    private readonly Topic _ratios;   // well used
    private readonly Topic _ratio;    // the typo twin
    private readonly Topic _unused;
    private readonly Topic _forces;   // another subject
    private readonly Student _ali;

    public TopicAdminServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _math = new Subject { TenantId = _tenantId, Name = "Math" };
        _physics = new Subject { TenantId = _tenantId, Name = "Physics" };
        _course = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Grade 7 Math" };
        _ratios = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Ratios" };
        _ratio = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "ratio" };
        _unused = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Geometry" };
        _forces = new Topic { TenantId = _tenantId, SubjectId = _physics.Id, Name = "Forces" };
        _ali = new Student { TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Ali", LastName = "Test", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.AddRange(_math, _physics, _course, _ratios, _ratio, _unused, _forces, _ali);

        // Ratios: two bank questions and an exam Ali got right. ratio: one of each kind, Ali got it wrong.
        _db.Context.Questions.AddRange(Bank(_ratios, "r1"), Bank(_ratios, "r2"), Bank(_ratio, "r3"));
        var exam = new Exam { TenantId = _tenantId, CourseId = _course.Id, Title = "Quiz", Status = AssessmentStatus.Closed };
        var q1 = new ExamQuestion { ExamId = exam.Id, QuestionText = "a", QuestionType = QuestionType.ShortAnswer, Points = 1, SortOrder = 1, TopicId = _ratios.Id };
        var q2 = new ExamQuestion { ExamId = exam.Id, QuestionText = "b", QuestionType = QuestionType.ShortAnswer, Points = 1, SortOrder = 2, TopicId = _ratio.Id };
        exam.Questions.Add(q1);
        exam.Questions.Add(q2);
        var attempt = new ExamAttempt
        {
            TenantId = _tenantId, ExamId = exam.Id, StudentId = _ali.Id, Status = AttemptStatus.Graded,
            StartedAtUtc = _clock.UtcNow.AddDays(-1), SubmittedAtUtc = _clock.UtcNow.AddDays(-1)
        };
        attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = q1.Id, AwardedPoints = 1 });
        attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = q2.Id, AwardedPoints = 0 });
        var arena = new Domain.Arena.Arena { TenantId = _tenantId, CourseId = _course.Id, Title = "Friday", JoinCode = "123456" };
        arena.Questions.Add(new ArenaQuestion { ArenaId = arena.Id, QuestionText = "c", TopicId = _ratio.Id });
        var assignment = new Assignment { TenantId = _tenantId, CourseId = _course.Id, Title = "Worksheet", TopicId = _ratio.Id };
        var round = new RematchSet { TenantId = _tenantId, StudentId = _ali.Id, CourseId = _course.Id, CreatedAtUtc = _clock.UtcNow };
        round.Questions.Add(new RematchQuestion { RematchSetId = round.Id, TopicId = _ratio.Id, QuestionText = "d" });
        _db.Context.AddRange(exam, attempt, arena, assignment, round);
        _db.Context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Question Bank(Topic topic, string text) => new()
    {
        TenantId = _tenantId, SubjectId = topic.SubjectId, TopicId = topic.Id, QuestionText = text, QuestionType = BankQuestionType.ShortAnswer
    };

    private TopicAdminService Service() => new(
        _db.Repo<Topic>(), _db.Repo<Subject>(), _db.Repo<Question>(), _db.Repo<ExamQuestion>(), _db.Repo<Exam>(),
        _db.Repo<ArenaQuestion>(), _db.Repo<Domain.Arena.Arena>(), _db.Repo<Assignment>(), _db.Repo<RematchQuestion>(),
        _db.Repo<RematchSet>(), _db.UnitOfWork);

    private MasteryService Mastery() => new(
        _db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<RematchSet>(), _db.Repo<Topic>(),
        _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock);

    [Fact]
    public async Task Lists_the_subjects_topics_with_usage_and_points_the_typo_at_its_twin()
    {
        var list = await Service().ListAsync(_math.Id);

        Assert.Equal(["Geometry", "ratio", "Ratios"], list.Topics.Select(t => t.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        var ratios = list.Topics.Single(t => t.Id == _ratios.Id);
        var ratio = list.Topics.Single(t => t.Id == _ratio.Id);
        Assert.Equal((2, 1, 0, 0, 0, 3), (ratios.BankQuestions, ratios.ExamQuestions, ratios.ArenaQuestions, ratios.Assignments, ratios.RematchQuestions, ratios.Total));
        Assert.Equal((1, 1, 1, 1, 1, 5), (ratio.BankQuestions, ratio.ExamQuestions, ratio.ArenaQuestions, ratio.Assignments, ratio.RematchQuestions, ratio.Total));
        // "Ratios" is used less, so it is the one pointed at the busier "ratio".
        Assert.Equal(_ratio.Id, ratios.LikelyDuplicateOf);
        Assert.Null(ratio.LikelyDuplicateOf);
        Assert.Null(list.Topics.Single(t => t.Id == _unused.Id).LikelyDuplicateOf);
    }

    [Fact]
    public async Task Rename_refuses_a_name_another_topic_has()
    {
        var renamed = await Service().RenameAsync(_unused.Id, new RenameTopicRequest("  Shapes "));
        Assert.Equal("Shapes", renamed.Name);
        await Assert.ThrowsAsync<ConflictException>(() => Service().RenameAsync(_unused.Id, new RenameTopicRequest("RATIOS")));
        await Assert.ThrowsAsync<ConflictException>(() => Service().RenameAsync(_unused.Id, new RenameTopicRequest(" ")));
    }

    [Fact]
    public async Task Merge_moves_every_tag_and_combines_the_students_results()
    {
        Assert.Equal(2, (await Mastery().GetStudentAsync(_ali.Id, null)).Topics.Count);

        var merged = await Service().MergeAsync(_ratio.Id, new MergeTopicRequest(_ratios.Id));

        Assert.Equal(8, merged.Total);
        Assert.DoesNotContain((await Service().ListAsync(_math.Id)).Topics, t => t.Id == _ratio.Id);
        var only = Assert.Single((await Mastery().GetStudentAsync(_ali.Id, null)).Topics);
        Assert.Equal(("Ratios", 2, 50m), (only.TopicName, only.EvidenceCount, only.Score));

        // The old name is freed before the soft delete (the unique name index still sees deleted
        // rows), so typing "ratio" later creates a fresh topic. The test context hard-deletes, so
        // the tracked entity is where the tombstone shows.
        Assert.Equal($"ratio ~{_ratio.Id:N}", _ratio.Name);
    }

    [Fact]
    public async Task Merge_stays_within_one_subject()
    {
        await Assert.ThrowsAsync<ConflictException>(() => Service().MergeAsync(_forces.Id, new MergeTopicRequest(_ratios.Id)));
        await Assert.ThrowsAsync<ConflictException>(() => Service().MergeAsync(_ratios.Id, new MergeTopicRequest(_ratios.Id)));
    }

    [Fact]
    public async Task Only_an_unused_topic_can_be_deleted()
    {
        await Assert.ThrowsAsync<ConflictException>(() => Service().DeleteAsync(_ratio.Id));
        await Service().DeleteAsync(_unused.Id);
        Assert.DoesNotContain((await Service().ListAsync(_math.Id)).Topics, t => t.Id == _unused.Id);
    }
}

