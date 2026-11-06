using Microsoft.Extensions.Options;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class MasteryRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Topic = Guid.NewGuid();

    private static MasteryEvidence E(decimal fraction, int daysAgo, decimal weight = 1m) =>
        new(Topic, Now.AddDays(-daysAgo), fraction, weight, MasterySource.Exam);

    [Fact]
    public void Score_is_the_weighted_share_of_points_earned()
    {
        Assert.Equal(75m, MasteryRules.Score([E(1, 0), E(0.5m, 0)], Now));
        Assert.Equal(83.3m, MasteryRules.Score([E(1, 0, weight: 2), E(0.5m, 0)], Now));
        Assert.Null(MasteryRules.Score([], Now));
    }

    [Fact]
    public void Newer_results_count_more_so_a_fixed_gap_reads_as_improving()
    {
        // Failed 90 days ago (two half-lives: a quarter of the weight), aced it today.
        var score = MasteryRules.Score([E(0, 90), E(1, 0)], Now)!.Value;
        Assert.Equal(80m, score);
    }

    [Fact]
    public void Evidence_after_the_as_of_date_is_ignored()
    {
        Assert.Equal(0m, MasteryRules.Score([E(0, 40), E(1, 0)], Now.AddDays(-30)));
    }

    [Theory]
    [InlineData(49.9, 5, MasteryLevel.Weak)]
    [InlineData(50, 5, MasteryLevel.Shaky)]
    [InlineData(69.9, 5, MasteryLevel.Shaky)]
    [InlineData(70, 5, MasteryLevel.Solid)]
    [InlineData(85, 3, MasteryLevel.Mastered)]
    [InlineData(100, 2, MasteryLevel.Solid)] // one or two lucky answers are not mastery
    public void Level_thresholds(double score, int evidence, MasteryLevel expected)
    {
        Assert.Equal(expected, MasteryRules.Level((decimal)score, evidence));
    }

    [Fact]
    public void Trend_compares_now_with_thirty_days_ago()
    {
        // Then: only the old failure (0). Now: the recent success outweighs it (0.93 vs 0.40 weight).
        Assert.Equal(70m, MasteryRules.Trend([E(0, 60), E(1, 5)], Now));
        Assert.Null(MasteryRules.Trend([E(1, 5)], Now)); // nothing older to compare with
        Assert.Equal(0m, MasteryRules.Trend([E(1, 60), E(0, 50)], Now)); // no new results, no change
    }
}

public class TopicServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly Subject _math;
    private readonly Course _course;
    private readonly Topic _fractions;

    public TopicServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Grade 7 Math" };
        _fractions = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Fractions" };
        _db.Context.AddRange(_math, _course, _fractions);
        _db.Context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private TopicService Service() => new(_db.Repo<Topic>(), _db.Repo<Course>());

    [Fact]
    public async Task Names_match_existing_topics_case_insensitively_and_new_ones_are_created()
    {
        var ids = await Service().ResolveAsync(_course.Id,
            [new TopicRef(null, "  fractions "), null, new TopicRef(null, "Ratios"), new TopicRef(null, "RATIOS"), new TopicRef(null, " ")]);
        await _db.UnitOfWork.SaveChangesAsync();

        Assert.Equal(_fractions.Id, ids[0]);
        Assert.Null(ids[1]);
        Assert.NotNull(ids[2]);
        Assert.Equal(ids[2], ids[3]); // one new topic, not two
        Assert.Null(ids[4]);
        var ratios = _db.Context.Topics.Single(t => t.Id == ids[2]);
        Assert.Equal(("Ratios", _math.Id, _tenantId), (ratios.Name, ratios.SubjectId, ratios.TenantId));
    }

    [Fact]
    public async Task An_id_wins_over_a_name_and_must_be_visible_to_the_tenant()
    {
        var ids = await Service().ResolveAsync(_course.Id, [new TopicRef(_fractions.Id, "Something else")]);
        Assert.Equal(_fractions.Id, ids[0]);

        var foreign = new Topic { TenantId = Guid.NewGuid(), SubjectId = Guid.NewGuid(), Name = "Theirs" };
        _db.Context.Topics.Add(foreign);
        await _db.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() =>
            Service().ResolveAsync(_course.Id, [new TopicRef(foreign.Id, null)]));
    }

    [Fact]
    public async Task Lists_the_course_subject_topics()
    {
        var other = new Subject { TenantId = _tenantId, Name = "Physics" };
        _db.Context.AddRange(other, new Topic { TenantId = _tenantId, SubjectId = other.Id, Name = "Forces" },
            new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Algebra" });
        await _db.Context.SaveChangesAsync();

        var topics = await Service().ListForCourseAsync(_course.Id);
        Assert.Equal(["Algebra", "Fractions"], topics.Select(t => t.Name));
    }
}

public class MasteryServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc) };
    private readonly Subject _math;
    private readonly Course _course;
    private readonly Course _otherCourse;
    private readonly Group _group;
    private readonly Student _ali;
    private readonly Student _mona;
    private readonly Topic _fractions;
    private readonly Topic _ratios;

    public MasteryServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Grade 7 Math" };
        _otherCourse = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Summer revision" };
        _group = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Saturday" };
        _ali = NewStudent("Ali", "Ahmed", "علي", "أحمد");
        _mona = NewStudent("Mona", "Said", "منى", "سعيد");
        _fractions = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Fractions" };
        _ratios = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Ratios" };
        _db.Context.AddRange(_math, _course, _otherCourse, _group, _ali, _mona, _fractions, _ratios);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = _group.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _group.Id, StudentId = _mona.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string first, string last, string firstAr, string lastAr) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = first, LastName = last,
        FirstNameAr = firstAr, LastNameAr = lastAr, EnrollmentDateUtc = _clock.UtcNow
    };

    private MasteryService Service() => new(
        _db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<Domain.Practice.RematchSet>(), _db.Repo<Topic>(),
        _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock);

    /// <summary>An exam whose questions carry the given topics (null = untagged), 2 points each.</summary>
    private Exam AddExam(Course course, params Topic?[] topics)
    {
        var exam = new Exam { TenantId = _tenantId, CourseId = course.Id, Title = "Quiz" };
        var order = 0;
        foreach (var topic in topics)
            exam.Questions.Add(new ExamQuestion
            {
                ExamId = exam.Id, QuestionType = QuestionType.ShortAnswer, QuestionText = $"Q{++order}",
                Points = 2, SortOrder = order, TopicId = topic?.Id
            });
        _db.Context.Exams.Add(exam);
        _db.Context.SaveChanges();
        return exam;
    }

    /// <summary>One attempt with the awarded points per question, in question order.</summary>
    private void AddAttempt(Exam exam, Student student, int daysAgo, AttemptStatus status, params decimal?[] awarded)
    {
        var at = _clock.UtcNow.AddDays(-daysAgo);
        var attempt = new ExamAttempt
        {
            TenantId = _tenantId, ExamId = exam.Id, StudentId = student.Id, StartedAtUtc = at,
            SubmittedAtUtc = status == AttemptStatus.InProgress ? null : at, Status = status
        };
        var questions = exam.Questions.OrderBy(q => q.SortOrder).ToList();
        for (var i = 0; i < awarded.Length; i++)
            attempt.Answers.Add(new ExamAnswer
            {
                ExamAttemptId = attempt.Id, ExamQuestionId = questions[i].Id, AnswerText = "x", AwardedPoints = awarded[i]
            });
        _db.Context.ExamAttempts.Add(attempt);
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task Student_topics_come_from_tagged_exam_answers_weakest_first()
    {
        var exam = AddExam(_course, _fractions, _ratios, _ratios, null);
        AddAttempt(exam, _ali, 1, AttemptStatus.Graded, 2, 0, 1, 2);

        var mastery = await Service().GetStudentAsync(_ali.Id, null);

        Assert.Equal("علي أحمد", mastery.StudentNameAr);
        Assert.Collection(mastery.Topics,
            r => Assert.Equal(("Ratios", 25m, MasteryLevel.Weak, 2), (r.TopicName, r.Score, r.Level, r.EvidenceCount)),
            f => Assert.Equal(("Fractions", 100m, MasteryLevel.Solid, 1), (f.TopicName, f.Score, f.Level, f.EvidenceCount)));
    }

    [Fact]
    public async Task Unscored_answers_and_attempts_still_in_progress_do_not_count()
    {
        var exam = AddExam(_course, _fractions, _ratios);
        AddAttempt(exam, _ali, 1, AttemptStatus.Submitted, 2, null); // ratios essay awaits grading
        AddAttempt(exam, _mona, 1, AttemptStatus.InProgress, 0, 0);

        var ali = await Service().GetStudentAsync(_ali.Id, null);
        Assert.Equal(["Fractions"], ali.Topics.Select(t => t.TopicName));
        Assert.Empty((await Service().GetStudentAsync(_mona.Id, null)).Topics);
    }

    [Fact]
    public async Task Assignments_and_arena_answers_count_with_their_own_weights()
    {
        var assignment = new Assignment
        {
            TenantId = _tenantId, CourseId = _course.Id, Title = "Ratio worksheet", MaxScore = 10, TopicId = _ratios.Id
        };
        assignment.Submissions.Add(new AssignmentSubmission
        {
            AssignmentId = assignment.Id, StudentId = _ali.Id, SubmittedAtUtc = _clock.UtcNow, Score = 10,
            GradedAtUtc = _clock.UtcNow
        });
        var arena = new Domain.Arena.Arena
        {
            TenantId = _tenantId, CourseId = _course.Id, Title = "Friday", JoinCode = "123456", Status = ArenaStatus.Finished
        };
        var question = new ArenaQuestion { ArenaId = arena.Id, QuestionText = "1:2 = 2:?", TopicId = _ratios.Id };
        arena.Questions.Add(question);
        var player = new ArenaPlayer { TenantId = _tenantId, ArenaId = arena.Id, StudentId = _ali.Id, Name = "Ali" };
        player.Answers.Add(new ArenaAnswer
        {
            ArenaPlayerId = player.Id, ArenaQuestionId = question.Id, SelectedOptionId = Guid.NewGuid(),
            AnsweredAtUtc = _clock.UtcNow, IsCorrect = false
        });
        arena.Players.Add(player);
        _db.Context.AddRange(assignment, arena);
        await _db.Context.SaveChangesAsync();

        var ratios = Assert.Single((await Service().GetStudentAsync(_ali.Id, null)).Topics);
        // Assignment 10/10 at weight 2, a wrong arena answer at weight 0.5: 2 / 2.5.
        Assert.Equal((80m, 2), (ratios.Score, ratios.EvidenceCount));

        arena.IsDeleted = true;
        await _db.Context.SaveChangesAsync();
        Assert.Equal(100m, Assert.Single((await Service().GetStudentAsync(_ali.Id, null)).Topics).Score);
    }

    [Fact]
    public async Task Group_heatmap_covers_its_course_only_and_leads_with_the_weakest_topic()
    {
        var exam = AddExam(_course, _fractions, _ratios);
        AddAttempt(exam, _ali, 2, AttemptStatus.Graded, 2, 0);
        AddAttempt(exam, _mona, 2, AttemptStatus.Graded, 2, 1);
        // Work in another course never reaches this group's heatmap.
        var revision = AddExam(_otherCourse, _ratios);
        AddAttempt(revision, _ali, 1, AttemptStatus.Graded, 2);

        var map = await Service().GetGroupAsync(_group.Id);

        Assert.Equal(("Saturday", "Grade 7 Math"), (map.GroupName, map.CourseTitle));
        Assert.Collection(map.Topics,
            r => Assert.Equal(("Ratios", 25m, 2, 1, 1), (r.TopicName, r.AverageScore, r.AssessedCount, r.WeakCount, r.ShakyCount)),
            f => Assert.Equal(("Fractions", 100m, 2, 0, 0), (f.TopicName, f.AverageScore, f.AssessedCount, f.WeakCount, f.ShakyCount)));
        Assert.Equal(["Ali Ahmed", "Mona Said"], map.Students.Select(s => s.StudentName));
        Assert.Equal(0m, map.Students[0].Cells.Single(c => c.TopicId == _ratios.Id).Score);

        // The student view without a course sees both courses' ratios results.
        var ali = await Service().GetStudentAsync(_ali.Id, null);
        Assert.Equal(2, ali.Topics.Single(t => t.TopicId == _ratios.Id).EvidenceCount);
        var aliInCourse = await Service().GetStudentAsync(_ali.Id, _course.Id);
        Assert.Equal(1, aliInCourse.Topics.Single(t => t.TopicId == _ratios.Id).EvidenceCount);
    }
}

/// <summary>Topic tagging through the exam, Arena and assignment services.</summary>
public class TopicTaggingTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeFileStorage _storage = new();
    private readonly Subject _math;
    private readonly Course _course;
    private readonly FakeCurrentUser _teacher;

    public TopicTaggingTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Grade 7 Math" };
        _db.Context.AddRange(_math, _course);
        _db.Context.SaveChanges();
        _teacher = new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher] };
    }

    public void Dispose() => _db.Dispose();

    private TopicService Topics() => new(_db.Repo<Topic>(), _db.Repo<Course>());

    private ExamService Exams() => new(
        _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<ExamQuestionImage>(), _db.Repo<Course>(),
        _db.Repo<Domain.Lessons.Lesson>(), _db.Repo<ExamAttempt>(), _db.Repo<Question>(), Topics(),
        new QuestionImageFileCleaner(_db.Repo<QuestionImage>(), _db.Repo<ExamQuestionImage>(), _storage),
        _storage, new FakeStreamTokenService(), _db.UnitOfWork, _teacher,
        new ExamPayloadValidator(), _clock, Options.Create(new AppOptions()));

    private ArenaService Arenas() => new(
        _db.Repo<Domain.Arena.Arena>(), _db.Repo<ArenaQuestion>(), _db.Repo<ArenaPlayer>(), _db.Repo<ArenaAnswer>(),
        _db.Repo<StudentXpEvent>(), _db.Repo<Course>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.Repo<Student>(),
        _db.Repo<Exam>(), _db.Repo<Question>(), Topics(), new FakeAiToolsService(), new FakeNotificationService(),
        new FakeArenaRealtimeNotifier(), _db.UnitOfWork, _teacher, _clock,
        new CreateArenaRequestValidator(), new UpdateArenaRequestValidator(),
        new ReplaceArenaQuestionsRequestValidator(), new GenerateArenaQuestionsRequestValidator());

    private ExamPayload Payload(params ExamQuestionPayload[] questions) => new(
        _course.Id, null, "Quiz", null, 30, null, null, AssessmentStatus.Published, questions);

    private static ExamQuestionPayload Short(string text, string? topicName = null, Guid? topicId = null) =>
        new(QuestionType.ShortAnswer, text, 1, "x", null, [], TopicId: topicId, TopicName: topicName);

    [Fact]
    public async Task Exam_questions_save_and_return_their_topic()
    {
        var exam = await Exams().CreateAsync(Payload(Short("Q1", "Ratios"), Short("Q2")));

        Assert.Equal("Ratios", exam.Questions[0].TopicName);
        Assert.NotNull(exam.Questions[0].TopicId);
        Assert.Null(exam.Questions[1].TopicId);

        // The edit form round-trips the id; the topic stays the same one.
        var again = await Exams().UpdateAsync(exam.Id, Payload(
            Short("Q1", "Ratios", exam.Questions[0].TopicId), Short("Q2", "ratios")));
        Assert.All(again.Questions, q => Assert.Equal(exam.Questions[0].TopicId, q.TopicId));
        Assert.Single(_db.Context.Topics);
    }

    [Fact]
    public async Task Exam_topics_can_be_retagged_after_students_have_answered()
    {
        var exam = await Exams().CreateAsync(Payload(Short("Q1"), Short("Q2", "Fractions")));
        _db.Context.ExamAttempts.Add(new ExamAttempt
        {
            TenantId = _tenantId, ExamId = exam.Id, StudentId = Guid.NewGuid(), StartedAtUtc = _clock.UtcNow,
            Status = AttemptStatus.Graded
        });
        await _db.Context.SaveChangesAsync();

        var retagged = await Exams().SetQuestionTopicsAsync(exam.Id, new SetQuestionTopicsRequest(
        [
            new QuestionTopicItem(exam.Questions[0].Id, null, "Ratios"),
            new QuestionTopicItem(exam.Questions[1].Id, null, null)
        ]));

        Assert.Equal("Ratios", retagged.Questions[0].TopicName);
        Assert.Null(retagged.Questions[1].TopicId);

        await Assert.ThrowsAsync<NotFoundException>(() => Exams().SetQuestionTopicsAsync(exam.Id,
            new SetQuestionTopicsRequest([new QuestionTopicItem(Guid.NewGuid(), null, "Ratios")])));
    }

    [Fact]
    public async Task Arena_questions_take_topics_from_the_bank_and_the_ai_request_and_retag_after_the_game()
    {
        var ratios = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Ratios" };
        var bank = new Question
        {
            TenantId = _tenantId, SubjectId = _math.Id, TopicId = ratios.Id, QuestionText = "Is 1:2 the same as 2:4?",
            QuestionType = BankQuestionType.TrueFalse, CorrectAnswer = "true"
        };
        _db.Context.AddRange(ratios, bank);
        await _db.Context.SaveChangesAsync();

        var arenas = Arenas();
        var arena = await arenas.CreateAsync(new CreateArenaRequest(_course.Id, null, "Friday"));
        arena = await arenas.ImportFromBankAsync(arena.Id, new ImportFromBankRequest([bank.Id]));
        arena = await arenas.GenerateQuestionsAsync(arena.Id, new GenerateArenaQuestionsRequest("Percentages", 4, "Medium", "en"));

        Assert.Equal("Ratios", arena.Questions[0].TopicName);
        Assert.All(arena.Questions.Skip(1), q => Assert.Equal("Percentages", q.TopicName));

        var game = _db.Context.Arenas.Single(a => a.Id == arena.Id);
        game.Status = ArenaStatus.Finished;
        await _db.Context.SaveChangesAsync();

        arena = await arenas.SetQuestionTopicsAsync(arena.Id, new SetQuestionTopicsRequest(
            [new QuestionTopicItem(arena.Questions[1].Id, ratios.Id, null)]));
        Assert.Equal("Ratios", arena.Questions[1].TopicName);
    }
}
