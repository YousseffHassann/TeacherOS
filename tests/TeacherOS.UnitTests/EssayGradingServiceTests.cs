using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// AI essay grading: the model answer is the opt-in, scores land as AI-graded awaiting the
/// teacher's review, and a teacher's score is never overwritten.
/// </summary>
public class EssayGradingServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly ScriptedCompletionProvider _ai = new();
    private readonly ExamAttemptService _attempts;
    private readonly EssayGradingService _grading;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly Exam _exam;
    private readonly ExamQuestion _mcq;
    private readonly ExamOption _mcqCorrect;
    /// <summary>Essay WITH a model answer — the AI grades it.</summary>
    private readonly ExamQuestion _essayWithModel;
    /// <summary>Essay WITHOUT a model answer — stays manual.</summary>
    private readonly ExamQuestion _essayManual;

    public EssayGradingServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Physics 11" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        var user = new User { TenantId = _tenantId, FirstName = "Ali", LastName = "Ahmed", Email = "ali@demo.local", PasswordHash = "x" };
        _student = new Student
        {
            TenantId = _tenantId, UserId = user.Id, FirstName = "Ali", LastName = "Ahmed",
            EnrollmentDateUtc = _clock.UtcNow
        };

        _exam = new Exam
        {
            TenantId = _tenantId, CourseId = course.Id, GroupId = group.Id,
            Title = "Mechanics", DurationMinutes = 30, Status = AssessmentStatus.Published
        };
        _mcqCorrect = new ExamOption { OptionText = "Yes", IsCorrect = true, SortOrder = 1 };
        _mcq = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Mcq, QuestionText = "Is inertia a thing?",
            Points = 2, SortOrder = 1, Options = { _mcqCorrect, new ExamOption { OptionText = "No", SortOrder = 2 } }
        };
        _essayWithModel = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Essay, QuestionText = "Explain Newton's first law.",
            Points = 5, SortOrder = 2,
            CorrectAnswer = "A body stays at rest or in uniform motion unless a net external force acts on it."
        };
        _essayManual = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Essay, QuestionText = "Describe an experiment.",
            Points = 3, SortOrder = 3
        };
        _exam.Questions.Add(_mcq);
        _exam.Questions.Add(_essayWithModel);
        _exam.Questions.Add(_essayManual);

        _db.Context.AddRange(subject, course, group, user, _student, _exam);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var studentUser = new FakeCurrentUser { TenantId = _tenantId, UserId = user.Id, Roles = [RoleNames.Student] };
        var lessonGates = new LessonGateService(
            _db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _clock);
        _attempts = new ExamAttemptService(
            _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.Repo<ExamAnswer>(),
            _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.AnswerPhotos(studentUser), _db.UnitOfWork,
            studentUser,
            new FakeStreamTokenService(),
            lessonGates, TestEntitlements.Create(_db, _clock, gates: lessonGates), _notifications, _clock, Options.Create(new AppOptions()));
        _grading = new EssayGradingService(
            _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.AnswerPhotos(studentUser), _ai, _notifications, _db.UnitOfWork, _clock,
            NullLogger<EssayGradingService>.Instance);
    }

    private async Task<Guid> SubmitAsync(string? withModelAnswer = "Objects keep moving unless a force acts.", string? manualAnswer = "I did an experiment.")
    {
        await _attempts.StartAsync(_exam.Id);
        var result = await _attempts.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),          // +2 auto
            new SubmitAnswerItem(_essayWithModel.Id, withModelAnswer, null),
            new SubmitAnswerItem(_essayManual.Id, manualAnswer, null)
        ]));
        return result.AttemptId;
    }

    [Fact]
    public async Task GradeAttempt_ScoresOnlyEssaysWithModelAnswer_AndFlagsForReview()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[{"index":0,"points":4,"feedback":"Covered the law, missed 'net external force'."}]}""";

        var result = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        Assert.Equal(1, result.AnswersGraded);
        Assert.Equal(0, result.AnswersSkipped);
        var review = await _attempts.GetAttemptAsync(attemptId);
        var graded = review.Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(4m, graded.AwardedPoints);
        Assert.Equal(GradeSource.Ai, graded.GradedBy);
        Assert.Equal(4m, graded.AiSuggestedPoints);
        Assert.Contains("net external force", graded.AiFeedback);
        Assert.False(graded.IsCorrect);
        // The essay without a model answer is untouched: still manual.
        var manual = review.Answers.Single(a => a.QuestionId == _essayManual.Id);
        Assert.Null(manual.AwardedPoints);
        Assert.Null(manual.GradedBy);
        // Totals include the AI score; the attempt is not final because one answer is still pending.
        Assert.Equal(6m, review.Summary.TotalScore);
        Assert.Equal(AttemptStatus.Submitted, review.Summary.Status);
        Assert.Equal(1, review.Summary.AiGradesAwaitingReview);
        Assert.Empty(_notifications.GradeAlerts);
    }

    [Theory]
    [InlineData("See my working in the photo.")]
    [InlineData(null)] // not the "blank answer" the grader zeroes without asking the model
    public async Task GradeAttempt_LeavesAPhotographedAnswerToTheTeacher(string? typed)
    {
        await _attempts.StartAsync(_exam.Id);
        await _attempts.AddAnswerPhotoAsync(_exam.Id, _essayWithModel.Id, TestPhotos.Jpeg());
        var submitted = await _attempts.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essayWithModel.Id, typed, null)]));

        var result = await _grading.GradeAttemptAsync(submitted.AttemptId, new AiGradeRequest());

        Assert.Equal(0, result.AnswersGraded);
        Assert.Null(_ai.LastPrompt); // the model only reads text: it was never asked
        var answer = Assert.Single((await _attempts.GetAttemptAsync(submitted.AttemptId)).Answers);
        Assert.Null(answer.AwardedPoints);
        Assert.Null(answer.GradedBy);
    }

    [Fact]
    public async Task GradeAttempt_PromptCarriesModelAnswerAndStudentAnswer_NotTheManualEssay()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[]}""";

        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        var prompt = Assert.IsType<AiPrompt>(_ai.LastPrompt);
        Assert.Equal(AiPromptKind.EssayGradingJson, prompt.Kind);
        Assert.Contains("net external force acts on it", prompt.User);
        Assert.Contains("Objects keep moving unless a force acts.", prompt.User);
        Assert.DoesNotContain("Describe an experiment.", prompt.User);
    }

    [Fact]
    public async Task GradeAttempt_FinalizesAttempt_WhenNothingElsePending_AndNotifiesOnce()
    {
        // Teacher grades the manual essay first; the AI pass then completes the attempt.
        var attemptId = await SubmitAsync();
        await _attempts.GradeAnswerAsync(attemptId, _essayManual.Id, new GradeAnswerRequest(3, null));
        Assert.Empty(_notifications.GradeAlerts);
        _ai.Reply = """{"grades":[{"index":0,"points":5,"feedback":"Complete."}]}""";

        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        var review = await _attempts.GetAttemptAsync(attemptId);
        Assert.Equal(AttemptStatus.Graded, review.Summary.Status);
        Assert.Equal(10m, review.Summary.TotalScore);
        var alert = Assert.Single(_notifications.GradeAlerts);
        Assert.Equal((_student.Id, _exam.Title, 10m, 10m, false), alert);
    }

    [Fact]
    public async Task GradeAttempt_RegradeThatMovesFinalTotal_NotifiesParentsAsUpdate()
    {
        var attemptId = await SubmitAsync();
        await _attempts.GradeAnswerAsync(attemptId, _essayManual.Id, new GradeAnswerRequest(3, null));
        _ai.Reply = """{"grades":[{"index":0,"points":3,"feedback":"First pass."}]}""";
        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());
        Assert.Equal((_student.Id, _exam.Title, 8m, 10m, false), Assert.Single(_notifications.GradeAlerts));

        // Teacher improves the model answer and re-runs the AI: the final total moves → parents hear again.
        _ai.Reply = """{"grades":[{"index":0,"points":4.5,"feedback":"Second pass."}]}""";
        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest(RegradeAiGraded: true));

        Assert.Equal(2, _notifications.GradeAlerts.Count);
        Assert.Equal((_student.Id, _exam.Title, 9.5m, 10m, true), _notifications.GradeAlerts[^1]);
    }

    [Fact]
    public async Task TeacherReviewOfAiScore_OnFinalAttempt_NotifiesOnlyWhenTheScoreChanges()
    {
        var attemptId = await SubmitAsync();
        await _attempts.GradeAnswerAsync(attemptId, _essayManual.Id, new GradeAnswerRequest(3, null));
        _ai.Reply = """{"grades":[{"index":0,"points":4,"feedback":"Nearly."}]}""";
        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());
        Assert.Equal((_student.Id, _exam.Title, 9m, 10m, false), Assert.Single(_notifications.GradeAlerts));

        // Confirming the AI's score is the review, but the parents already have this total.
        await _attempts.GradeAnswerAsync(attemptId, _essayWithModel.Id, new GradeAnswerRequest(4, "Agreed"));
        Assert.Single(_notifications.GradeAlerts);

        // Changing it sends the corrected total.
        await _attempts.GradeAnswerAsync(attemptId, _essayWithModel.Id, new GradeAnswerRequest(5, "Full marks after all"));
        Assert.Equal(2, _notifications.GradeAlerts.Count);
        Assert.Equal((_student.Id, _exam.Title, 10m, 10m, true), _notifications.GradeAlerts[^1]);
    }

    [Fact]
    public async Task GradeAttempt_NeverOverwritesTeacherScore_EvenWhenRegrading()
    {
        var attemptId = await SubmitAsync();
        await _attempts.GradeAnswerAsync(attemptId, _essayWithModel.Id, new GradeAnswerRequest(2, "Teacher says 2"));
        _ai.Reply = """{"grades":[{"index":0,"points":5,"feedback":"Should not apply."}]}""";

        var result = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest(RegradeAiGraded: true));

        Assert.Equal(0, result.AnswersGraded);
        Assert.Null(_ai.LastPrompt); // nothing eligible → no model call at all
        var answer = (await _attempts.GetAttemptAsync(attemptId)).Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(2m, answer.AwardedPoints);
        Assert.Equal(GradeSource.Teacher, answer.GradedBy);
    }

    [Fact]
    public async Task GradeAttempt_RegradesEarlierAiScore_OnlyWhenAsked()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[{"index":0,"points":3,"feedback":"First pass."}]}""";
        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        _ai.Reply = """{"grades":[{"index":0,"points":4.5,"feedback":"Second pass."}]}""";
        var withoutFlag = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());
        Assert.Equal(0, withoutFlag.AnswersGraded);

        var withFlag = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest(RegradeAiGraded: true));
        Assert.Equal(1, withFlag.AnswersGraded);
        var answer = (await _attempts.GetAttemptAsync(attemptId)).Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(4.5m, answer.AwardedPoints);
        Assert.Equal("Second pass.", answer.AiFeedback);
    }

    [Fact]
    public async Task TeacherSaving_TurnsAiGradeIntoTeacherGrade()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[{"index":0,"points":4,"feedback":"Nearly."}]}""";
        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        // Confirming the same score is the review: the flag clears, the AI suggestion is kept.
        var review = await _attempts.GradeAnswerAsync(attemptId, _essayWithModel.Id, new GradeAnswerRequest(4, null));

        var answer = review.Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(GradeSource.Teacher, answer.GradedBy);
        Assert.Equal(4m, answer.AiSuggestedPoints);
        Assert.Equal("Nearly.", answer.AiFeedback);
        Assert.Equal(0, review.Summary.AiGradesAwaitingReview);
    }

    [Fact]
    public async Task GradeAttempt_ClampsAndRoundsPoints_ToHalfSteps_WithinMax()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[{"index":0,"points":"7.3","feedback":"Over the top."}]}""";

        await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        var answer = (await _attempts.GetAttemptAsync(attemptId)).Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(5m, answer.AwardedPoints); // clamped to the question's max
        Assert.True(answer.IsCorrect);
        Assert.Equal(3.5m, EssayGradingService.ClampToHalfPoints(3.3m, 5));
        Assert.Equal(0m, EssayGradingService.ClampToHalfPoints(-1m, 5));
    }

    [Fact]
    public async Task GradeAttempt_BlankAnswer_ScoresZeroWithoutCallingTheModel()
    {
        var attemptId = await SubmitAsync(withModelAnswer: "   ");

        var result = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        Assert.Equal(1, result.AnswersGraded);
        Assert.Null(_ai.LastPrompt);
        var answer = (await _attempts.GetAttemptAsync(attemptId)).Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Equal(0m, answer.AwardedPoints);
        Assert.Equal(GradeSource.Ai, answer.GradedBy);
    }

    [Fact]
    public async Task GradeAttempt_UnparseableReply_IsAConflict_AndLeavesTheAnswerPending()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = "Sorry, I cannot grade this.";

        await Assert.ThrowsAsync<ConflictException>(() => _grading.GradeAttemptAsync(attemptId, new AiGradeRequest()));

        var answer = (await _attempts.GetAttemptAsync(attemptId)).Answers.Single(a => a.QuestionId == _essayWithModel.Id);
        Assert.Null(answer.AwardedPoints);
    }

    [Fact]
    public async Task GradeAttempt_OmittedIndex_StaysPending_AndCountsAsSkipped()
    {
        var attemptId = await SubmitAsync();
        // Fenced JSON (models do that despite instructions) with an index we never asked about.
        _ai.Reply = "```json\n{\"grades\":[{\"index\":7,\"points\":5}]}\n```";

        var result = await _grading.GradeAttemptAsync(attemptId, new AiGradeRequest());

        Assert.Equal(0, result.AnswersGraded);
        Assert.Equal(1, result.AnswersSkipped);
    }

    [Fact]
    public async Task GradeExam_CoversEverySubmittedAttempt_AndReportsCounts()
    {
        var attemptId = await SubmitAsync();
        _ai.Reply = """{"grades":[{"index":0,"points":4,"feedback":"ok"}]}""";

        var result = await _grading.GradeExamAsync(_exam.Id, new AiGradeRequest());

        Assert.Equal(1, result.AttemptsProcessed);
        Assert.Equal(1, result.AnswersGraded);
        Assert.Equal(0, result.AttemptsFailed);
        Assert.Null(result.Error);
        var summary = (await _attempts.GetResultsAsync(_exam.Id)).Attempts.Single(a => a.AttemptId == attemptId);
        Assert.Equal(1, summary.AiGradesAwaitingReview);
    }

    [Fact]
    public async Task GradeExam_SpentQuota_StopsEarly_AndReportsTheMessage()
    {
        await SubmitAsync();
        _ai.Throw = new AiQuotaExceededException();

        var result = await _grading.GradeExamAsync(_exam.Id, new AiGradeRequest());

        Assert.Equal(0, result.AnswersGraded);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task GradeExam_ProviderFailure_CountsTheAttempt_WithoutThrowing()
    {
        await SubmitAsync();
        _ai.Throw = new InvalidOperationException("boom");

        var result = await _grading.GradeExamAsync(_exam.Id, new AiGradeRequest());

        Assert.Equal(1, result.AttemptsFailed);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task GradeAttempt_InProgressAttempt_IsRejected()
    {
        var started = await _attempts.StartAsync(_exam.Id);

        await Assert.ThrowsAsync<ConflictException>(() => _grading.GradeAttemptAsync(started.AttemptId, new AiGradeRequest()));
    }

    [Fact]
    public void ParseGrades_TakesNumbersAndStrings_DropsUnknownIndexes()
    {
        var parsed = EssayGradingService.ParseGrades(
            """{"grades":[{"index":0,"points":2.5,"feedback":" fine "},{"index":1,"points":"3"},{"index":9,"points":1},{"index":2}]}""",
            expectedCount: 3);

        Assert.Equal(2, parsed.Count);
        Assert.Equal((2.5m, "fine"), (parsed[0].Points, parsed[0].Feedback));
        Assert.Equal((3m, (string?)null), (parsed[1].Points, parsed[1].Feedback));
    }

    public void Dispose() => _db.Dispose();

    private sealed class ScriptedCompletionProvider : IAiCompletionProvider
    {
        public string Reply { get; set; } = """{"grades":[]}""";
        public Exception? Throw { get; set; }
        public AiPrompt? LastPrompt { get; private set; }

        public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
        {
            LastPrompt = prompt;
            if (Throw is not null) throw Throw;
            return Task.FromResult(new AiCompletion(Reply, "fake-model"));
        }
    }
}
