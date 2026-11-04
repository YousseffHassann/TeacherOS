using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.Practice;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class RematchRulesTests
{
    private static TopicMasteryDto T(string name, decimal score, MasteryLevel level) =>
        new(Guid.NewGuid(), name, score, level, 3, null, DateTime.UtcNow);

    [Fact]
    public void Focus_is_the_weakest_struggling_topics_or_else_the_solid_ones()
    {
        var focus = RematchRules.FocusTopics([
            T("Mastered", 95, MasteryLevel.Mastered), T("Shaky", 60, MasteryLevel.Shaky), T("Solid", 75, MasteryLevel.Solid),
            T("Weak", 20, MasteryLevel.Weak), T("Weak2", 40, MasteryLevel.Weak), T("Weak3", 45, MasteryLevel.Weak)]);
        Assert.Equal(["Weak", "Weak2", "Weak3"], focus.Select(t => t.TopicName)); // capped at three

        Assert.Equal(["Solid"], RematchRules.FocusTopics([T("Mastered", 95, MasteryLevel.Mastered), T("Solid", 75, MasteryLevel.Solid)])
            .Select(t => t.TopicName));
        Assert.Empty(RematchRules.FocusTopics([T("Mastered", 95, MasteryLevel.Mastered)]));
    }

    [Fact]
    public void Interleave_takes_turns_and_lets_the_weakest_topic_fill_the_gaps()
    {
        IReadOnlyList<IReadOnlyList<string>> perTopic = [["a1", "a2", "a3", "a4"], ["b1"], []];
        Assert.Equal(["a1", "b1", "a2", "a3"], RematchRules.Interleave(perTopic, 4));
        Assert.Equal(["a1", "b1", "a2", "a3", "a4"], RematchRules.Interleave(perTopic, 8));
    }

    [Fact]
    public void Only_questions_gradable_on_the_spot_are_served()
    {
        Question Q(BankQuestionType type, string? answer = null, int correct = 1, bool image = false)
        {
            var q = new Question { QuestionText = "q", QuestionType = type, CorrectAnswer = answer };
            for (var i = 0; i < 3; i++) q.Choices.Add(new QuestionChoice { ChoiceText = $"c{i}", IsCorrect = i < correct });
            if (image) q.Images.Add(new QuestionImage { StoragePath = "x.png" });
            return q;
        }
        Assert.Equal(RematchQuestionType.Mcq, RematchRules.FormatOf(Q(BankQuestionType.Mcq)));
        Assert.Null(RematchRules.FormatOf(Q(BankQuestionType.Mcq, correct: 2)));
        Assert.Null(RematchRules.FormatOf(Q(BankQuestionType.Mcq, image: true)));
        Assert.Equal(RematchQuestionType.TrueFalse, RematchRules.FormatOf(Q(BankQuestionType.TrueFalse, " True ")));
        Assert.Equal(RematchQuestionType.ShortAnswer, RematchRules.FormatOf(Q(BankQuestionType.Mathematical, "$x=2$")));
        Assert.Null(RematchRules.FormatOf(Q(BankQuestionType.ShortAnswer)));
        Assert.Null(RematchRules.FormatOf(Q(BankQuestionType.Essay, "anything")));
    }
}

public class RematchServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc) };
    private readonly Subject _math;
    private readonly Course _course;
    private readonly Student _ali;
    private readonly Student _mona;
    private readonly Topic _ratios;
    private readonly Topic _fractions;
    private readonly Topic _geometry;
    private readonly FakeCurrentUser _user;

    public RematchServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _math = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Grade 7 Math" };
        var group = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Saturday" };
        _ali = NewStudent("Ali");
        _mona = NewStudent("Mona");
        _ratios = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Ratios" };
        _fractions = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Fractions" };
        _geometry = new Topic { TenantId = _tenantId, SubjectId = _math.Id, Name = "Geometry" };
        _db.Context.AddRange(_math, _course, group, _ali, _mona, _ratios, _fractions, _geometry);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = group.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = group.Id, StudentId = _mona.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = _ali.UserId, Roles = [RoleNames.Student] };
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string first) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = first, LastName = "Test", EnrollmentDateUtc = _clock.UtcNow
    };

    private MasteryService Mastery() => new(
        _db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<RematchSet>(), _db.Repo<Topic>(),
        _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock);

    private RematchService Service() => new(
        _db.Repo<RematchSet>(), _db.Repo<Question>(), _db.Repo<Exam>(), _db.Repo<Course>(), _db.Repo<Topic>(),
        _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.Repo<StudentXpEvent>(), Mastery(), _db.UnitOfWork, _user, _clock);

    private void As(Student student) { _user.UserId = student.UserId; _user.Roles = [RoleNames.Student]; }

    /// <summary>Mastery evidence: one graded exam answer per (topic, points earned of 1).</summary>
    private void GiveResults(Student student, params (Topic Topic, decimal Earned)[] results)
    {
        var exam = new Exam { TenantId = _tenantId, CourseId = _course.Id, Title = "Past quiz", Status = AssessmentStatus.Closed };
        var attempt = new ExamAttempt
        {
            TenantId = _tenantId, ExamId = exam.Id, StudentId = student.Id, StartedAtUtc = _clock.UtcNow.AddDays(-3),
            SubmittedAtUtc = _clock.UtcNow.AddDays(-3), Status = AttemptStatus.Graded
        };
        var order = 0;
        foreach (var (topic, earned) in results)
        {
            var question = new ExamQuestion
            {
                ExamId = exam.Id, QuestionType = QuestionType.ShortAnswer, QuestionText = $"past {++order}", Points = 1,
                SortOrder = order, TopicId = topic.Id
            };
            exam.Questions.Add(question);
            attempt.Answers.Add(new ExamAnswer
            {
                ExamAttemptId = attempt.Id, ExamQuestionId = question.Id, AnswerText = "x", AwardedPoints = earned
            });
        }
        _db.Context.AddRange(exam, attempt);
        _db.Context.SaveChanges();
    }

    private Question Bank(Topic topic, string text, BankQuestionType type = BankQuestionType.Mcq, string? answer = null,
        QuestionReviewStatus status = QuestionReviewStatus.Approved, Guid? subjectId = null)
    {
        var q = new Question
        {
            TenantId = _tenantId, SubjectId = subjectId ?? _math.Id, TopicId = topic.Id, QuestionText = text,
            QuestionType = type, CorrectAnswer = answer, ReviewStatus = status, Explanation = $"why {text}"
        };
        if (type == BankQuestionType.Mcq)
        {
            q.Choices.Add(new QuestionChoice { ChoiceText = "right", IsCorrect = true, DisplayOrder = 0 });
            q.Choices.Add(new QuestionChoice { ChoiceText = "wrong", IsCorrect = false, DisplayOrder = 1 });
        }
        _db.Context.Questions.Add(q);
        _db.Context.SaveChanges();
        return q;
    }

    private static Guid Right(RematchQuestionDto q) => q.Options.Single(o => o.Text == "right").Id;
    private static Guid Wrong(RematchQuestionDto q) => q.Options.Single(o => o.Text == "wrong").Id;

    [Fact]
    public async Task A_round_practises_the_weakest_topics_with_gradable_approved_questions()
    {
        GiveResults(_ali, (_ratios, 0), (_fractions, 0.6m), (_geometry, 1));
        for (var i = 1; i <= 6; i++) Bank(_ratios, $"ratio {i}");
        Bank(_fractions, "fraction 1");
        Bank(_fractions, "fraction tf", BankQuestionType.TrueFalse, "false");
        Bank(_fractions, "fraction essay", BankQuestionType.Essay);
        Bank(_fractions, "fraction pending", status: QuestionReviewStatus.PendingReview);
        Bank(_geometry, "geometry 1"); // Solid, not practised while weaker topics exist
        var physics = new Subject { TenantId = _tenantId, Name = "Physics" };
        _db.Context.Subjects.Add(physics);
        _db.Context.SaveChanges();
        Bank(_ratios, "other subject", subjectId: physics.Id);

        var round = await Service().StartAsync(new StartRematchRequest(_course.Id));

        Assert.Equal(8, round.QuestionCount);
        Assert.Equal(["Ratios", "Fractions", "Ratios", "Fractions"], round.Questions.Take(4).Select(q => q.TopicName));
        Assert.Equal(6, round.Questions.Count(q => q.TopicName == "Ratios"));
        Assert.DoesNotContain(round.Questions, q => q.QuestionText is "fraction essay" or "fraction pending" or "geometry 1" or "other subject");
        Assert.All(round.Questions, q => Assert.Null(q.CorrectOptionId));
        Assert.All(round.Questions, q => Assert.Null(q.Explanation));

        // Starting again resumes the same round.
        Assert.Equal(round.Id, (await Service().StartAsync(new StartRematchRequest(_course.Id))).Id);
    }

    [Fact]
    public async Task Questions_an_upcoming_or_open_exam_uses_are_held_back()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "in next week's exam");
        Bank(_ratios, "in a closed exam");
        Bank(_ratios, "free to practise");
        var upcoming = new Exam
        {
            TenantId = _tenantId, CourseId = _course.Id, Title = "Next week", Status = AssessmentStatus.Draft,
            AvailableToUtc = _clock.UtcNow.AddDays(7)
        };
        upcoming.Questions.Add(new ExamQuestion { ExamId = upcoming.Id, QuestionText = "in next week's exam ", QuestionType = QuestionType.Mcq });
        var closed = new Exam { TenantId = _tenantId, CourseId = _course.Id, Title = "Old", Status = AssessmentStatus.Closed };
        closed.Questions.Add(new ExamQuestion { ExamId = closed.Id, QuestionText = "in a closed exam", QuestionType = QuestionType.Mcq });
        _db.Context.AddRange(upcoming, closed);
        await _db.Context.SaveChangesAsync();

        var round = await Service().StartAsync(new StartRematchRequest(_course.Id));

        Assert.Equal(["free to practise", "in a closed exam"], round.Questions.Select(q => q.QuestionText).Order());
    }

    [Fact]
    public async Task Answers_get_instant_feedback_and_finishing_awards_xp_and_feeds_the_mastery_map()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "mcq");
        Bank(_ratios, "tf", BankQuestionType.TrueFalse, "true");
        Bank(_ratios, "typed", BankQuestionType.FillBlank, "$x = 2$");
        var service = Service();
        var round = await service.StartAsync(new StartRematchRequest(_course.Id));
        var byText = round.Questions.ToDictionary(q => q.QuestionText);

        round = await service.AnswerAsync(round.Id, new AnswerRematchRequest(byText["mcq"].Id, Wrong(byText["mcq"]), null));
        var mcq = round.Questions.Single(q => q.QuestionText == "mcq");
        Assert.Equal((true, false, Right(byText["mcq"]), "why mcq"), (mcq.Answered, mcq.IsCorrect, mcq.CorrectOptionId!.Value, mcq.Explanation));
        Assert.Equal(RematchStatus.Open, round.Status);

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.AnswerAsync(round.Id, new AnswerRematchRequest(mcq.Id, Right(byText["mcq"]), null)));

        round = await service.AnswerAsync(round.Id, new AnswerRematchRequest(byText["tf"].Id, null, "TRUE"));
        round = await service.AnswerAsync(round.Id, new AnswerRematchRequest(byText["typed"].Id, null, "x=2"));

        Assert.Equal((RematchStatus.Completed, 2, XpRules.RematchPoints(2)), (round.Status, round.CorrectCount, round.XpAwarded));
        var xp = Assert.Single(_db.Context.StudentXpEvents);
        Assert.Equal((XpSource.RematchCompleted, 30, "2/3", round.Id), (xp.Source, xp.Points, xp.Label, xp.ReferenceId!.Value));

        // The 3-day-old 0/1 exam answer (weight 1, decayed to 0.95) plus 2 of 3 practice answers
        // right at weight 0.75 each: 1.5 / 3.2.
        var ratios = Assert.Single((await Mastery().GetStudentAsync(_ali.Id, _course.Id)).Topics);
        Assert.Equal((4, 46.8m), (ratios.EvidenceCount, ratios.Score));
    }

    [Fact]
    public async Task Only_the_first_rounds_of_a_day_earn_xp()
    {
        GiveResults(_ali, (_ratios, 0));
        var service = Service();
        for (var round = 1; round <= XpRules.RematchXpRoundsPerDay + 1; round++)
        {
            Bank(_ratios, $"q{round}"); // a fresh question each round (right answers are not served again)
            var set = await service.StartAsync(new StartRematchRequest(_course.Id));
            var only = Assert.Single(set.Questions);
            set = await service.AnswerAsync(set.Id, new AnswerRematchRequest(only.Id, Right(only), null));
            Assert.Equal(round <= XpRules.RematchXpRoundsPerDay ? XpRules.RematchPoints(1) : 0, set.XpAwarded);
        }
        Assert.False((await service.GetMineAsync()).Courses.Single().EarnsXp);

        _clock.UtcNow = _clock.UtcNow.AddDays(1).AddMinutes(1);
        Assert.True((await service.GetMineAsync()).Courses.Single().EarnsXp);
    }

    [Fact]
    public async Task A_round_is_private_to_its_student_and_needs_an_enrolled_course()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "mcq");
        var round = await Service().StartAsync(new StartRematchRequest(_course.Id));

        As(_mona);
        await Assert.ThrowsAsync<NotFoundException>(() => Service().GetAsync(round.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => Service().AnswerAsync(round.Id,
            new AnswerRematchRequest(round.Questions[0].Id, Right(round.Questions[0]), null)));

        var elsewhere = new Course { TenantId = _tenantId, SubjectId = _math.Id, Title = "Not mine" };
        _db.Context.Courses.Add(elsewhere);
        await _db.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().StartAsync(new StartRematchRequest(elsewhere.Id)));
    }

    [Fact]
    public async Task Without_results_or_questions_there_is_nothing_to_start()
    {
        var mine = await Service().GetMineAsync();
        Assert.Empty(Assert.Single(mine.Courses).FocusTopics);
        await Assert.ThrowsAsync<ConflictException>(() => Service().StartAsync(new StartRematchRequest(_course.Id)));

        GiveResults(_ali, (_ratios, 0)); // weak, but the bank has nothing on ratios
        Assert.Equal(["Ratios"], (await Service().GetMineAsync()).Courses.Single().FocusTopics);
        await Assert.ThrowsAsync<ConflictException>(() => Service().StartAsync(new StartRematchRequest(_course.Id)));
    }

    [Fact]
    public async Task A_question_answered_right_is_not_served_again_soon()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "got it");
        Bank(_ratios, "missed it");
        var service = Service();
        var round = await service.StartAsync(new StartRematchRequest(_course.Id));
        foreach (var q in round.Questions)
            round = await service.AnswerAsync(round.Id,
                new AnswerRematchRequest(q.Id, q.QuestionText == "got it" ? Right(q) : Wrong(q), null));

        var next = await service.StartAsync(new StartRematchRequest(_course.Id));
        Assert.Equal(["missed it"], next.Questions.Select(q => q.QuestionText));
    }

    [Fact]
    public async Task Two_answers_racing_on_one_round_cannot_both_save()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "one");
        Bank(_ratios, "two");
        var round = await Service().StartAsync(new StartRematchRequest(_course.Id));
        _db.Context.ChangeTracker.Clear();

        // Another tab answers while this request is saving.
        _db.BeforeNextSave = async () =>
        {
            await using var other = _db.OpenConcurrentContext();
            var set = await other.RematchSets.SingleAsync();
            set.AnsweredCount += 1;
            await other.SaveChangesAsync();
        };

        await Assert.ThrowsAsync<ConflictException>(() => Service().AnswerAsync(round.Id,
            new AnswerRematchRequest(round.Questions[0].Id, Right(round.Questions[0]), null)));
    }

    [Fact]
    public async Task Staff_see_a_students_finished_rounds_and_students_cannot()
    {
        GiveResults(_ali, (_ratios, 0));
        Bank(_ratios, "mcq");
        var round = await Service().StartAsync(new StartRematchRequest(_course.Id));
        await Service().AnswerAsync(round.Id, new AnswerRematchRequest(round.Questions[0].Id, Right(round.Questions[0]), null));

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().GetStudentHistoryAsync(_ali.Id, null));

        _user.Roles = [RoleNames.Teacher];
        var history = Assert.Single(await Service().GetStudentHistoryAsync(_ali.Id, _course.Id));
        Assert.Equal((1, 1), (history.CorrectCount, history.QuestionCount));
        Assert.Equal(["Ratios"], history.Topics);
    }
}
