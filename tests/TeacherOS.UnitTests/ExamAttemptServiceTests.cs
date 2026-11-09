using Microsoft.Extensions.Options;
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

public class ExamAttemptServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly FakeFileStorage _files = new();
    private readonly ExamAttemptService _service;
    private readonly AnswerPhotoStore _photos;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly Exam _exam;
    private readonly ExamQuestion _mcq;
    private readonly ExamOption _mcqCorrect;
    private readonly ExamOption _mcqWrong;
    private readonly ExamQuestion _trueFalse;
    private readonly ExamQuestion _shortAnswer;
    private readonly ExamQuestion _essay;

    public ExamAttemptServiceTests()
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
            Title = "Quiz 1", DurationMinutes = 30, Status = AssessmentStatus.Published
        };
        _mcqCorrect = new ExamOption { OptionText = "Resistance to change in motion", IsCorrect = true, SortOrder = 1 };
        _mcqWrong = new ExamOption { OptionText = "A type of force", IsCorrect = false, SortOrder = 2 };
        _mcq = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Mcq, QuestionText = "What is inertia?",
            Points = 2, SortOrder = 1, Options = { _mcqCorrect, _mcqWrong }
        };
        _trueFalse = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.TrueFalse,
            QuestionText = "Force equals mass times acceleration.", Points = 1, SortOrder = 2, CorrectAnswer = "true"
        };
        _shortAnswer = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.ShortAnswer,
            QuestionText = "Unit of force?", Points = 2, SortOrder = 3, CorrectAnswer = "Newton"
        };
        _essay = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Essay,
            QuestionText = "Explain Newton's first law.", Points = 5, SortOrder = 4
        };
        _exam.Questions.Add(_mcq);
        _exam.Questions.Add(_trueFalse);
        _exam.Questions.Add(_shortAnswer);
        _exam.Questions.Add(_essay);

        _db.Context.AddRange(subject, course, group, user, _student, _exam);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var studentUser = new FakeCurrentUser { TenantId = _tenantId, UserId = user.Id, Roles = [RoleNames.Student] };
        var lessonGates = new LessonGateService(
            _db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _clock);
        _photos = _db.AnswerPhotos(studentUser, _files);
        _service = new ExamAttemptService(
            _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.Repo<ExamAnswer>(),
            _db.Repo<Student>(), _db.Repo<GroupStudent>(), _photos, _db.UnitOfWork,
            studentUser,
            new FakeStreamTokenService(),
            lessonGates, TestEntitlements.Create(_db, _clock, gates: lessonGates), _notifications, _clock, Options.Create(new AppOptions()));
    }

    [Fact]
    public async Task Start_HidesCorrectAnswers()
    {
        var attempt = await _service.StartAsync(_exam.Id);

        Assert.Equal(4, attempt.Questions.Count);
        // The student-facing shape has no IsCorrect/CorrectAnswer members at all;
        // verify options come through for MCQ.
        var mcq = attempt.Questions.Single(q => q.QuestionType == QuestionType.Mcq);
        Assert.Equal(2, mcq.Options.Count);
    }

    [Fact]
    public async Task Start_QuestionsCarryImages_WithTokenedUrls()
    {
        // Explicit DbSet add: on a tracked parent, navigation discovery would mark the
        // client-id'd child Modified instead of Added (same rule ExamService follows).
        _db.Context.ExamQuestionImages.Add(new ExamQuestionImage
        {
            ExamQuestionId = _mcq.Id, StoragePath = "question-images/fig.png", Caption = "diagram", SortOrder = 0
        });
        _db.Context.SaveChanges();

        var attempt = await _service.StartAsync(_exam.Id);

        var mcq = attempt.Questions.Single(q => q.QuestionType == QuestionType.Mcq);
        var image = Assert.Single(mcq.Images);
        Assert.Equal("diagram", image.Caption);
        // Tokened url on the exam stream route — never a storage path.
        Assert.Equal(
            $"/api/v1/exams/question-images/{image.Id}/stream?token={FakeStreamTokenService.TokenFor(image.Id)}",
            image.Url);
        Assert.Empty(attempt.Questions.Single(q => q.QuestionType == QuestionType.Essay).Images);
    }

    [Fact]
    public async Task Start_ResumeKeepsQuestionOrder()
    {
        var first = await _service.StartAsync(_exam.Id);
        var resumed = await _service.StartAsync(_exam.Id);

        Assert.Equal(first.AttemptId, resumed.AttemptId);
        Assert.Equal(first.Questions.Select(q => q.Id), resumed.Questions.Select(q => q.Id));
    }

    [Fact]
    public async Task Submit_AutoGradesObjectiveQuestions_EssayStaysPending()
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),            // +2
            new SubmitAnswerItem(_trueFalse.Id, "TRUE", null),              // +1 (case-insensitive)
            new SubmitAnswerItem(_shortAnswer.Id, "  newton ", null),       // +2 (trim + case-insensitive)
            new SubmitAnswerItem(_essay.Id, "Objects keep their state...", null) // pending
        ]));

        Assert.Equal(AttemptStatus.Submitted, result.Status);
        Assert.True(result.PendingManualGrading);
        Assert.Equal(5m, result.TotalScore);
        Assert.Equal(10m, result.MaxScore);
    }

    [Fact]
    public async Task Submit_WrongAnswers_ScoreZero_AndFullyGradedWithoutEssay()
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id),
            new SubmitAnswerItem(_trueFalse.Id, "false", null),
            new SubmitAnswerItem(_shortAnswer.Id, "Joule", null)
        ]));

        Assert.Equal(AttemptStatus.Graded, result.Status); // no essay answered → nothing manual
        Assert.False(result.PendingManualGrading);
        Assert.Equal(0m, result.TotalScore);
    }

    [Fact]
    public async Task ManualGrading_EssayCompletesAttempt_AndTotalRecomputes()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),   // +2
            new SubmitAnswerItem(_essay.Id, "Long answer", null)   // manual
        ]));

        var review = await _service.GradeAnswerAsync(
            submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, "Good, missed one point"));

        Assert.Equal(AttemptStatus.Graded, review.Summary.Status);
        Assert.Equal(6m, review.Summary.TotalScore); // 2 auto + 4 manual
        var essay = review.Answers.Single(a => a.QuestionType == QuestionType.Essay);
        Assert.Equal("Good, missed one point", essay.TeacherComment);
    }

    [Fact]
    public async Task Submit_FullyAutoGraded_NotifiesParentsOfGrade()
    {
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "true", null)
        ]));

        var alert = Assert.Single(_notifications.GradeAlerts);
        Assert.Equal((_student.Id, _exam.Title, 3m, 10m, false), alert);
    }

    [Fact]
    public async Task Submit_PendingManualGrading_DoesNotNotifyParentsYet()
    {
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_essay.Id, "Long answer", null)
        ]));

        Assert.Empty(_notifications.GradeAlerts);
    }

    [Fact]
    public async Task ManualGrading_FinalGradeNotifiesParents()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),   // +2
            new SubmitAnswerItem(_essay.Id, "Long answer", null)   // manual
        ]));

        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));
        var alert = Assert.Single(_notifications.GradeAlerts);
        Assert.Equal((_student.Id, _exam.Title, 6m, 10m, false), alert);
    }

    [Fact]
    public async Task ManualGrading_PartialProgress_DoesNotNotifyUntilFinal()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_shortAnswer.Id, "some answer", null), // auto-graded wrong → 0
            new SubmitAnswerItem(_essay.Id, "Long answer", null)        // manual, pending
        ]));

        // Teacher overrides the auto-graded short answer while the essay is still pending.
        await _service.GradeAnswerAsync(submitted.AttemptId, _shortAnswer.Id, new GradeAnswerRequest(1, null));
        Assert.Empty(_notifications.GradeAlerts); // attempt is not final yet

        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));
        var alert = Assert.Single(_notifications.GradeAlerts);
        Assert.Equal((_student.Id, _exam.Title, 5m, 10m, false), alert);
    }

    [Fact]
    public async Task Regrade_ChangedScore_NotifiesParentsAgainAsUpdate()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),   // +2
            new SubmitAnswerItem(_essay.Id, "Long answer", null)   // manual
        ]));
        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));

        // Teacher reviews the essay again and corrects the score → parents get the new grade.
        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(5, "Rechecked"));

        Assert.Equal(2, _notifications.GradeAlerts.Count);
        Assert.Equal((_student.Id, _exam.Title, 7m, 10m, true), _notifications.GradeAlerts[^1]);
    }

    [Fact]
    public async Task Regrade_SameScore_DoesNotNotifyParentsAgain()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_essay.Id, "Long answer", null)
        ]));
        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));

        // Only the comment changed — nothing new to tell the parents.
        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, "Well done"));

        Assert.Single(_notifications.GradeAlerts);
    }

    [Fact]
    public async Task LessonQuiz_Regrade_DoesNotNotifyParents()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_essay.Id, "Long answer", null)
        ]));

        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));
        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(5, null));

        Assert.Empty(_notifications.GradeAlerts);
    }

    [Fact]
    public async Task LessonQuiz_GradedAttempt_DoesNotNotifyParents()
    {
        LinkLesson(); // retakeable practice, not a reportable exam
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id)]));

        Assert.Empty(_notifications.GradeAlerts);
    }

    [Fact]
    public async Task GradeAnswer_OverMaxPoints_IsRejected()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essay.Id, "Answer", null)
        ]));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(6, null)));
    }

    [Fact]
    public async Task Submit_Twice_IsRejected()
    {
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([]));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([])));
        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Submit_AfterDurationExpires_IsRejected()
    {
        await _service.StartAsync(_exam.Id);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(40); // duration 30 + grace 2 exceeded

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([])));
    }

    [Fact]
    public async Task Start_OutsideAvailabilityWindow_IsRejected()
    {
        _exam.AvailableFromUtc = _clock.UtcNow.AddHours(1);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Start_DraftExam_IsRejected()
    {
        _exam.Status = AssessmentStatus.Draft;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));
    }

    /// <summary>Turns the fixture exam into a lesson quiz (the shape that allows retakes).</summary>
    private void LinkLesson()
    {
        var lesson = new Lesson { TenantId = _tenantId, CourseId = _exam.CourseId, Title = "Lesson 1", IsPublished = true };
        _db.Context.Add(lesson);
        _exam.LessonId = lesson.Id;
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task LessonQuiz_RequiresLessonVideosWatched()
    {
        LinkLesson();
        var video = new LessonResource
        {
            TenantId = _tenantId, LessonId = _exam.LessonId!.Value, ResourceType = LessonResourceType.Video,
            FileName = "clip.mp4", StoredPath = "lessons/clip.mp4"
        };
        _db.Context.Add(video);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));

        _db.Context.Add(new LessonResourceWatch
        {
            TenantId = _tenantId, LessonResourceId = video.Id, StudentId = _student.Id,
            WatchedSeconds = 60, DurationSeconds = 60, CompletedAtUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        var attempt = await _service.StartAsync(_exam.Id); // watched → the quiz opens
        Assert.Equal(_exam.Id, attempt.ExamId);
    }

    [Fact]
    public async Task LessonQuiz_FailedGradedAttempt_CanRetakeUntilPassed()
    {
        LinkLesson(); // PassPercent defaults to 50, max score 10
        var first = await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)])); // graded at 0 → failed

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        var retake = await _service.StartAsync(_exam.Id);
        Assert.NotEqual(first.AttemptId, retake.AttemptId);
        Assert.False(first.Questions.Select(q => q.Id).SequenceEqual(retake.Questions.Select(q => q.Id)));

        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),      // +2
            new SubmitAnswerItem(_trueFalse.Id, "true", null),        // +1
            new SubmitAnswerItem(_shortAnswer.Id, "Newton", null)])); // +2 → 5/10 = pass mark exactly
        Assert.Equal(retake.AttemptId, result.AttemptId);
        Assert.Equal(5m, result.TotalScore);

        // Passed now — no further retakes.
        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task LessonQuiz_FailedStudent_CannotReviewAnswers()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)]));

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.GetMyReviewAsync(_exam.Id));
    }

    [Fact]
    public async Task LessonQuiz_PassedStudent_CanReviewAnswers()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "true", null),
            new SubmitAnswerItem(_shortAnswer.Id, "Newton", null)]));

        var review = await _service.GetMyReviewAsync(_exam.Id);

        Assert.Equal(result.AttemptId, review.Summary.AttemptId);
        var mcqAnswer = review.Answers.Single(a => a.QuestionId == _mcq.Id);
        Assert.True(mcqAnswer.IsCorrect);
        Assert.Equal(_mcqCorrect.OptionText, mcqAnswer.CorrectAnswer);
    }

    [Fact]
    public async Task LessonQuiz_StudentReview_ShowsEssayModelAnswer_HidesAiNotes()
    {
        LinkLesson();
        _essay.CorrectAnswer = "A body keeps its state of motion unless a net force acts on it.";
        _db.Context.SaveChanges();
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "true", null),
            new SubmitAnswerItem(_shortAnswer.Id, "Newton", null),
            new SubmitAnswerItem(_essay.Id, "Bodies resist change.", null)]));
        // Simulate an AI pass, then the teacher finalizing it with their own comment.
        var stored = _db.Context.ExamAnswers.Single(a => a.ExamAttemptId == result.AttemptId && a.ExamQuestionId == _essay.Id);
        stored.AiSuggestedPoints = 3; stored.AiFeedback = "For the teacher's eyes"; stored.GradedBy = GradeSource.Ai;
        _db.Context.SaveChanges();
        await _service.GradeAnswerAsync(result.AttemptId, _essay.Id, new GradeAnswerRequest(5, "Well done"));

        var review = await _service.GetMyReviewAsync(_exam.Id);

        var essay = review.Answers.Single(a => a.QuestionId == _essay.Id);
        Assert.True(essay.IsCorrect); // full marks — the model answer shows all the same
        Assert.Equal(_essay.CorrectAnswer, essay.CorrectAnswer);
        Assert.Null(essay.AiFeedback);
        Assert.Null(essay.AiSuggestedPoints);
        Assert.Null(essay.GradedBy);
        Assert.Equal("Well done", essay.TeacherComment); // the teacher's own comment still shows
        Assert.Equal("Newton", review.Answers.Single(a => a.QuestionId == _shortAnswer.Id).CorrectAnswer);
    }

    [Fact]
    public async Task LessonQuiz_RetakeResumeKeepsShuffledOrder()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)]));

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        var retake = await _service.StartAsync(_exam.Id);
        var resumed = await _service.StartAsync(_exam.Id); // e.g. page refresh mid-attempt

        Assert.Equal(retake.AttemptId, resumed.AttemptId);
        Assert.Equal(retake.Questions.Select(q => q.Id), resumed.Questions.Select(q => q.Id));
    }

    [Fact]
    public async Task LessonQuiz_ReviewShowsThePassingAttempt_NotTheFailedOne()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)])); // 0/10 → failed

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        var retake = await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "true", null),
            new SubmitAnswerItem(_shortAnswer.Id, "Newton", null)])); // 5/10 → passed

        var review = await _service.GetMyReviewAsync(_exam.Id);

        Assert.Equal(retake.AttemptId, review.Summary.AttemptId);
        Assert.Equal(5m, review.Summary.TotalScore);
    }

    [Fact]
    public async Task GradeAnswer_ReviewCarriesQuestionImages()
    {
        _db.Context.ExamQuestionImages.Add(new ExamQuestionImage
        {
            ExamQuestionId = _essay.Id, StoragePath = "question-images/essay.png", Caption = "chart", SortOrder = 0
        });
        _db.Context.SaveChanges();

        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essay.Id, "Long answer", null)]));

        var review = await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(4, null));

        var essay = review.Answers.Single(a => a.QuestionId == _essay.Id);
        var image = Assert.Single(essay.Images);
        Assert.Equal("chart", image.Caption);
        Assert.StartsWith($"/api/v1/exams/question-images/{image.Id}/stream?token=", image.Url);
    }

    [Fact]
    public async Task LessonQuiz_MyReviewCarriesQuestionImages()
    {
        _db.Context.ExamQuestionImages.Add(new ExamQuestionImage
        {
            ExamQuestionId = _mcq.Id, StoragePath = "question-images/fig.png", Caption = "diagram", SortOrder = 0
        });
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "true", null),
            new SubmitAnswerItem(_shortAnswer.Id, "Newton", null)])); // passes

        var review = await _service.GetMyReviewAsync(_exam.Id);

        var mcqAnswer = review.Answers.Single(a => a.QuestionId == _mcq.Id);
        var image = Assert.Single(mcqAnswer.Images);
        Assert.Equal("diagram", image.Caption);
    }

    [Fact]
    public async Task StandaloneExam_GradedAttempt_CanBeReviewed_WhateverTheScore()
    {
        // No lesson link → no pass mark and no retake to protect: graded is enough.
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)])); // 0/10, graded

        var review = await _service.GetMyReviewAsync(_exam.Id);

        Assert.Equal(result.AttemptId, review.Summary.AttemptId);
        Assert.Equal(_mcqCorrect.OptionText, review.Answers.Single(a => a.QuestionId == _mcq.Id).CorrectAnswer);
    }

    [Fact]
    public async Task StandaloneExam_ReviewOpensOnlyOnceGraded()
    {
        _essay.CorrectAnswer = "A body keeps its state of motion unless a net force acts on it.";
        _db.Context.SaveChanges();

        await _service.StartAsync(_exam.Id); // in progress
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetMyReviewAsync(_exam.Id));

        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essay.Id, "Bodies resist change.", null)])); // awaiting manual grading
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetMyReviewAsync(_exam.Id));

        await _service.GradeAnswerAsync(submitted.AttemptId, _essay.Id, new GradeAnswerRequest(2, null));
        var review = await _service.GetMyReviewAsync(_exam.Id);

        Assert.Equal(_essay.CorrectAnswer, review.Answers.Single(a => a.QuestionId == _essay.Id).CorrectAnswer);
    }

    [Fact]
    public async Task LessonQuiz_RetakeInProgress_ClosesReview()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        var failed = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_essay.Id, "Bodies resist change.", null)]));
        await _service.GradeAnswerAsync(failed.AttemptId, _essay.Id, new GradeAnswerRequest(0, null)); // 2/10 → failed

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await _service.StartAsync(_exam.Id); // the retake, still open
        // The teacher re-marks the first attempt up to a pass while the retake is being answered.
        await _service.GradeAnswerAsync(failed.AttemptId, _essay.Id, new GradeAnswerRequest(5, null));

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetMyReviewAsync(_exam.Id));
    }

    [Fact]
    public async Task Review_StaysSealedUntilTheExamCloses()
    {
        _exam.AvailableToUtc = _clock.UtcNow.AddHours(2);
        _db.Context.SaveChanges();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id)])); // graded on the spot

        // Graded, but classmates can still sit the exam.
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetMyReviewAsync(_exam.Id));

        _clock.UtcNow = _exam.AvailableToUtc.Value;
        var review = await _service.GetMyReviewAsync(_exam.Id);

        Assert.Equal(_mcqCorrect.OptionText, review.Answers.Single(a => a.QuestionId == _mcq.Id).CorrectAnswer);
    }

    [Fact]
    public async Task Review_ListsSkippedQuestionsWithTheirKey()
    {
        _essay.CorrectAnswer = "A body keeps its state of motion unless a net force acts on it.";
        _db.Context.SaveChanges();
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_trueFalse.Id, "true", null)])); // the other three are skipped

        var review = await _service.GetMyReviewAsync(_exam.Id);

        // Every question, in the exam's order.
        Assert.Equal(
            new[] { _mcq.Id, _trueFalse.Id, _shortAnswer.Id, _essay.Id },
            review.Answers.Select(a => a.QuestionId));
        Assert.False(review.Answers.Single(a => a.QuestionId == _trueFalse.Id).Unanswered);

        var essay = review.Answers.Single(a => a.QuestionId == _essay.Id);
        Assert.True(essay.Unanswered);
        Assert.Null(essay.AnswerText);
        Assert.Equal(0m, essay.AwardedPoints);
        Assert.Equal(_essay.CorrectAnswer, essay.CorrectAnswer);
        Assert.Equal(_mcqCorrect.OptionText, review.Answers.Single(a => a.QuestionId == _mcq.Id).CorrectAnswer);

        // The teacher's grading view still lists only what was answered.
        Assert.Single((await _service.GetAttemptAsync(result.AttemptId)).Answers);
    }

    [Fact]
    public async Task LessonQuiz_PendingManualGrading_CannotRetake()
    {
        LinkLesson();
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essay.Id, "essay answer", null)])); // awaiting manual grading

        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task StandaloneExam_FailedAttempt_CannotRetake()
    {
        // No lesson link → the original single-attempt rule holds even after a fail.
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)]));

        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Results_AggregateScoresAndQuestionStats()
    {
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id),
            new SubmitAnswerItem(_trueFalse.Id, "false", null)
        ]));

        var results = await _service.GetResultsAsync(_exam.Id);

        Assert.Equal(1, results.SubmittedCount);
        Assert.Equal(2m, results.AverageScore);
        var mcqStat = results.QuestionStats.Single(s => s.QuestionId == _mcq.Id);
        Assert.Equal(1, mcqStat.Answered);
        Assert.Equal(1, mcqStat.Correct);
        var tfStat = results.QuestionStats.Single(s => s.QuestionId == _trueFalse.Id);
        Assert.Equal(0, tfStat.Correct);
    }

    // --- Extending the exam ---

    /// <summary>The teacher moves the exam's closing time through the edit form (questions untouched).</summary>
    private Task<ExamDto> RescheduleAsync(DateTime? closes, bool grantRetakes = false)
    {
        var exams = new ExamService(
            _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<ExamQuestionImage>(), _db.Repo<Course>(),
            _db.Repo<Lesson>(), _db.Repo<ExamAttempt>(), _db.Repo<TeacherOS.Domain.QuestionBank.Question>(),
            new TeacherOS.Application.Mastery.TopicService(_db.Repo<TeacherOS.Domain.QuestionBank.Topic>(), _db.Repo<Course>()),
            new QuestionImageFileCleaner(
                _db.Repo<TeacherOS.Domain.QuestionBank.QuestionImage>(), _db.Repo<ExamQuestionImage>(), _files),
            _files, new FakeStreamTokenService(), _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId },
            new ExamPayloadValidator(), _clock, Options.Create(new AppOptions()));
        return exams.UpdateAsync(_exam.Id, new ExamPayload(
            _exam.CourseId, _exam.GroupId, _exam.Title, _exam.Description, _exam.DurationMinutes,
            _exam.AvailableFromUtc, closes, _exam.Status, [], _exam.LessonId, _exam.PassPercent, grantRetakes));
    }

    private void ClosesIn(TimeSpan span)
    {
        _exam.AvailableToUtc = _clock.UtcNow + span;
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task TimedOutAttempt_StaysClosed_WithoutAnExtension()
    {
        // The student opened the paper and walked away: running out of time on its own never
        // hands out a fresh clock, or abandoning an attempt would buy unlimited reading time.
        await _service.StartAsync(_exam.Id);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(40);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([])));
    }

    [Fact]
    public async Task Extension_ResumesATimedOutAttempt_OnAFreshClock()
    {
        ClosesIn(TimeSpan.FromHours(1));
        var first = await _service.StartAsync(_exam.Id);
        await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg("Working.JPG"));
        _clock.UtcNow = _clock.UtcNow.AddHours(2); // never submitted; the exam closed meanwhile

        await RescheduleAsync(_clock.UtcNow.AddDays(1));
        _clock.UtcNow = _clock.UtcNow.AddHours(3); // the clock starts when the student comes back
        var resumed = await _service.StartAsync(_exam.Id);

        Assert.Equal(first.AttemptId, resumed.AttemptId);
        Assert.Equal(first.Questions.Select(q => q.Id), resumed.Questions.Select(q => q.Id));
        Assert.Equal(_clock.UtcNow.AddMinutes(_exam.DurationMinutes), resumed.DeadlineUtc);
        Assert.Single(resumed.Questions.Single(q => q.Id == _essay.Id).AnswerPhotos!);

        _clock.UtcNow = _clock.UtcNow.AddMinutes(20);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id)]));
        Assert.Equal(first.AttemptId, result.AttemptId);
    }

    [Fact]
    public async Task Extension_RestartsTheClockOnce()
    {
        ClosesIn(TimeSpan.FromHours(1));
        await _service.StartAsync(_exam.Id);
        _clock.UtcNow = _clock.UtcNow.AddHours(2);
        await RescheduleAsync(_clock.UtcNow.AddDays(1));
        await _service.StartAsync(_exam.Id); // the fresh clock

        _clock.UtcNow = _clock.UtcNow.AddMinutes(40); // walked away again
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Extension_LeavesALaterAbandonedAttemptClosed()
    {
        ClosesIn(TimeSpan.FromHours(1));
        await RescheduleAsync(_clock.UtcNow.AddDays(1));
        await _service.StartAsync(_exam.Id); // started after the extension

        _clock.UtcNow = _clock.UtcNow.AddMinutes(40);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Extension_ARunningAttemptKeepsItsClock_AndGainsTheExtraTime()
    {
        ClosesIn(TimeSpan.FromMinutes(10)); // a 30-minute exam the closing time would cut short
        var started = await _service.StartAsync(_exam.Id);
        Assert.Equal(_exam.AvailableToUtc!.Value, started.DeadlineUtc);

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await RescheduleAsync(_clock.UtcNow.AddDays(1));
        var resumed = await _service.StartAsync(_exam.Id);

        Assert.Equal(started.AttemptId, resumed.AttemptId);
        Assert.Equal(started.StartedAtUtc.AddMinutes(_exam.DurationMinutes), resumed.DeadlineUtc);
    }

    [Fact]
    public async Task Extension_WithoutRetakes_ASubmittedStudentStaysDone()
    {
        ClosesIn(TimeSpan.FromHours(1));
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqWrong.Id)]));
        _clock.UtcNow = _clock.UtcNow.AddHours(2);

        await RescheduleAsync(_clock.UtcNow.AddDays(1));

        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task Extension_GrantingRetakes_GivesASubmittedStudentOneMoreGo()
    {
        ClosesIn(TimeSpan.FromHours(1));
        var first = await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_essay.Id, "essay answer", null)])); // still awaiting grading
        _clock.UtcNow = _clock.UtcNow.AddHours(2);

        await RescheduleAsync(_clock.UtcNow.AddDays(1), grantRetakes: true);
        var retake = await _service.StartAsync(_exam.Id);
        Assert.NotEqual(first.AttemptId, retake.AttemptId);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_mcq.Id, null, _mcqCorrect.Id)]));

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await Assert.ThrowsAsync<ConflictException>(() => _service.StartAsync(_exam.Id));
    }

    [Fact]
    public async Task GrantingRetakes_WithoutExtending_IsRejected()
    {
        ClosesIn(TimeSpan.FromHours(1));
        await _service.StartAsync(_exam.Id);
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([]));

        // Same closing time, an earlier one, and one already past are not extensions.
        await Assert.ThrowsAsync<ConflictException>(() => RescheduleAsync(_exam.AvailableToUtc, grantRetakes: true));
        await Assert.ThrowsAsync<ConflictException>(() =>
            RescheduleAsync(_clock.UtcNow.AddMinutes(30), grantRetakes: true));
        _clock.UtcNow = _clock.UtcNow.AddHours(3);
        await Assert.ThrowsAsync<ConflictException>(() =>
            RescheduleAsync(_clock.UtcNow.AddHours(-1), grantRetakes: true));
    }

    // --- Photo answers ---

    [Fact]
    public async Task AnswerPhoto_SurvivesAResume_AndAPhotoAloneIsAnAnswerForTheTeacher()
    {
        await _service.StartAsync(_exam.Id);
        var photo = await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg("Working.JPG"));

        // Tokened url on the answer-photo stream route — never a storage path.
        Assert.Equal(
            $"/api/v1/answer-photos/{photo.Id}/stream?token={FakeStreamTokenService.TokenFor(photo.Id)}", photo.Url);
        Assert.StartsWith("answer-photos/", Assert.Single(_files.Files).Key);

        var resumed = await _service.StartAsync(_exam.Id);
        Assert.Equal(photo.Id, Assert.Single(resumed.Questions.Single(q => q.Id == _essay.Id).AnswerPhotos!).Id);
        Assert.Empty(resumed.Questions.Single(q => q.Id == _shortAnswer.Id).AnswerPhotos!);

        // Nothing typed at all: the photographed question still gets its answer row.
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([]));

        Assert.Equal(AttemptStatus.Submitted, result.Status);
        Assert.True(result.PendingManualGrading);
        var review = await _service.GetAttemptAsync(result.AttemptId);
        var essay = Assert.Single(review.Answers);
        Assert.Equal(_essay.Id, essay.QuestionId);
        Assert.Null(essay.AwardedPoints);
        Assert.Equal(photo.Id, Assert.Single(essay.AnswerPhotos!).Id);
    }

    [Fact]
    public async Task AnswerPhoto_OnShortAnswer_KeepsAWrongTextForTheTeacher()
    {
        await _service.StartAsync(_exam.Id);
        await _service.AddAnswerPhotoAsync(_exam.Id, _shortAnswer.Id, TestPhotos.Jpeg());

        // "Joule" alone would be marked wrong; with working attached, a person decides.
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_shortAnswer.Id, "Joule", null)]));

        Assert.Equal(AttemptStatus.Submitted, result.Status);
        Assert.True(result.PendingManualGrading);
        var answer = Assert.Single((await _service.GetAttemptAsync(result.AttemptId)).Answers);
        Assert.Null(answer.IsCorrect);
        Assert.Null(answer.AwardedPoints);
    }

    [Fact]
    public async Task AnswerPhoto_OnShortAnswer_ARightTextStillScoresAtOnce()
    {
        await _service.StartAsync(_exam.Id);
        await _service.AddAnswerPhotoAsync(_exam.Id, _shortAnswer.Id, TestPhotos.Jpeg());

        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_shortAnswer.Id, "newton", null)]));

        Assert.Equal(AttemptStatus.Graded, result.Status);
        Assert.Equal(2m, result.TotalScore);
    }

    [Fact]
    public async Task AnswerPhoto_IsRefused_ForObjectiveQuestions_NonImages_AndPastTheLimit()
    {
        await _service.StartAsync(_exam.Id);

        // The machine marks a choice; a photo has nothing to add to it.
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _mcq.Id, TestPhotos.Jpeg()));
        // The extension must be an image type, and the bytes must really be that image.
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg("working.pdf")));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Upload("<script>"u8.ToArray(), "page.jpg")));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id,
                TestPhotos.Upload(new byte[AnswerPhotoStore.MaxPhotoBytes + 1], "huge.jpg")));
        Assert.Empty(_files.Files);

        for (var i = 0; i < AnswerPhotoStore.MaxPerExamAnswer; i++)
            await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg());
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg()));
        Assert.Equal(AnswerPhotoStore.MaxPerExamAnswer, _files.Files.Count);
    }

    [Fact]
    public async Task AnswerPhoto_Remove_DeletesTheFile_ButNeverAnotherStudentsPhoto()
    {
        await _service.StartAsync(_exam.Id);
        var mine = await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg());
        var storedPath = Assert.Single(_files.Files).Key;

        var other = new Student { TenantId = _tenantId, FirstName = "Mona", LastName = "S", EnrollmentDateUtc = _clock.UtcNow };
        var othersAttempt = new ExamAttempt { TenantId = _tenantId, ExamId = _exam.Id, StudentId = other.Id, StartedAtUtc = _clock.UtcNow };
        var othersPhoto = new AnswerPhoto
        {
            TenantId = _tenantId, StudentId = other.Id, ExamAttemptId = othersAttempt.Id, ExamQuestionId = _essay.Id,
            StoragePath = "answer-photos/mona.jpg", SortOrder = 1
        };
        _db.Context.AddRange(other, othersAttempt, othersPhoto);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.RemoveAnswerPhotoAsync(_exam.Id, othersPhoto.Id));

        await _service.RemoveAnswerPhotoAsync(_exam.Id, mine.Id);

        Assert.Equal([storedPath], _files.Deleted);
        var resumed = await _service.StartAsync(_exam.Id);
        Assert.Empty(resumed.Questions.Single(q => q.Id == _essay.Id).AnswerPhotos!);
    }

    [Fact]
    public async Task AnswerPhoto_IsFrozenOnceTheAttemptIsSubmitted()
    {
        await _service.StartAsync(_exam.Id);
        var photo = await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg());
        await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([]));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg()));
        await Assert.ThrowsAsync<ConflictException>(() => _service.RemoveAnswerPhotoAsync(_exam.Id, photo.Id));
        Assert.Single(_files.Files);
    }

    [Fact]
    public async Task AnswerPhoto_IsRefusedAfterTheTimeRunsOut()
    {
        await _service.StartAsync(_exam.Id);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(_exam.DurationMinutes + 3); // past the grace window

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg()));
        Assert.Empty(_files.Files);
    }

    [Fact]
    public async Task AnswerPhoto_Stream_NeedsThePhotosOwnToken()
    {
        await _service.StartAsync(_exam.Id);
        var photo = await _service.AddAnswerPhotoAsync(_exam.Id, _essay.Id, TestPhotos.Jpeg("Working.JPG"));

        var stream = await _photos.OpenStreamAsync(photo.Id, FakeStreamTokenService.TokenFor(photo.Id));

        Assert.Equal("image/jpeg", stream.ContentType); // from the stored extension, not the client
        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _photos.OpenStreamAsync(photo.Id, FakeStreamTokenService.TokenFor(Guid.NewGuid())));
    }

    public void Dispose() => _db.Dispose();
}
