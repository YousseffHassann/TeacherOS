using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class LessonGateServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly LessonGateService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly Lesson _lesson1;
    private readonly Lesson _lesson2;
    private readonly Lesson _lesson3;
    private readonly Exam _quiz1; // lesson 1's quiz: 10 points, pass at 50%

    public LessonGateServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Math" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Algebra" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _student = new Student
        {
            TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Ali", LastName = "Ahmed",
            EnrollmentDateUtc = _clock.UtcNow
        };

        var day = _clock.UtcNow.Date;
        _lesson1 = new Lesson { TenantId = _tenantId, CourseId = course.Id, Title = "L1", IsPublished = true, LessonDateUtc = day.AddDays(-3) };
        _lesson2 = new Lesson { TenantId = _tenantId, CourseId = course.Id, Title = "L2", IsPublished = true, LessonDateUtc = day.AddDays(-2) };
        _lesson3 = new Lesson { TenantId = _tenantId, CourseId = course.Id, Title = "L3", IsPublished = true, LessonDateUtc = day.AddDays(-1) };

        _quiz1 = new Exam
        {
            TenantId = _tenantId, CourseId = course.Id, LessonId = _lesson1.Id,
            Title = "Quiz 1", Status = AssessmentStatus.Published, PassPercent = 50
        };
        _quiz1.Questions.Add(new ExamQuestion
        {
            ExamId = _quiz1.Id, QuestionType = QuestionType.Essay, QuestionText = "Q", Points = 10, SortOrder = 1
        });

        _db.Context.AddRange(subject, course, group, _student, _lesson1, _lesson2, _lesson3, _quiz1);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _service = new LessonGateService(
            _db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _clock);
    }

    private void AddAttempt(AttemptStatus status, decimal score)
    {
        _db.Context.Add(new ExamAttempt
        {
            TenantId = _tenantId, ExamId = _quiz1.Id, StudentId = _student.Id,
            StartedAtUtc = _clock.UtcNow, SubmittedAtUtc = _clock.UtcNow,
            Status = status, TotalScore = score
        });
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task UnpassedQuiz_LocksLaterLessons_NotItsOwn()
    {
        var locked = await _service.GetLockedLessonsAsync(_student.Id);

        Assert.False(locked.ContainsKey(_lesson1.Id)); // the quiz's own lesson stays open
        Assert.Equal(_quiz1.Id, locked[_lesson2.Id].ExamId);
        Assert.Equal(_quiz1.Id, locked[_lesson3.Id].ExamId);
        Assert.Equal("L1", locked[_lesson2.Id].GateLessonTitle);

        await _service.EnsureNotLockedAsync(_student.Id, _lesson1.Id); // no throw
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.EnsureNotLockedAsync(_student.Id, _lesson2.Id));
    }

    [Fact]
    public async Task FailedGradedAttempt_KeepsLock()
    {
        AddAttempt(AttemptStatus.Graded, 4); // 40% < 50%

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.True(locked.ContainsKey(_lesson2.Id));
    }

    [Fact]
    public async Task PassingAttempt_Unlocks_AtExactPassMark()
    {
        AddAttempt(AttemptStatus.Graded, 5); // exactly 50%

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Empty(locked);
    }

    [Fact]
    public async Task BestGradedAttemptCounts_AcrossRetakes()
    {
        AddAttempt(AttemptStatus.Graded, 2);
        AddAttempt(AttemptStatus.Graded, 7);

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Empty(locked);
    }

    [Fact]
    public async Task PendingManualGrading_DoesNotUnlock()
    {
        AddAttempt(AttemptStatus.Submitted, 10); // not fully graded yet

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.True(locked.ContainsKey(_lesson2.Id));
    }

    [Fact]
    public async Task ClosedAvailabilityWindow_StopsGating()
    {
        // A missed quiz deadline must never lock the rest of the course forever.
        _quiz1.AvailableToUtc = _clock.UtcNow.AddHours(-1);
        _db.Context.SaveChanges();

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Empty(locked);
    }

    [Fact]
    public async Task DraftQuiz_DoesNotGate()
    {
        _quiz1.Status = AssessmentStatus.Draft;
        _db.Context.SaveChanges();

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Empty(locked);
    }

    [Fact]
    public async Task EarliestUnpassedQuiz_IsReportedAsTheGate()
    {
        // A second quiz on lesson 2: lesson 3 should still point at lesson 1's quiz first.
        var quiz2 = new Exam
        {
            TenantId = _tenantId, CourseId = _quiz1.CourseId, LessonId = _lesson2.Id,
            Title = "Quiz 2", Status = AssessmentStatus.Published, PassPercent = 50
        };
        quiz2.Questions.Add(new ExamQuestion
        {
            ExamId = quiz2.Id, QuestionType = QuestionType.Essay, QuestionText = "Q", Points = 10, SortOrder = 1
        });
        _db.Context.Add(quiz2);
        _db.Context.SaveChanges();

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Equal(_quiz1.Id, locked[_lesson3.Id].ExamId);

        // Passing quiz 1 leaves lesson 3 locked behind quiz 2.
        AddAttempt(AttemptStatus.Graded, 10);
        locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.False(locked.ContainsKey(_lesson2.Id));
        Assert.Equal(quiz2.Id, locked[_lesson3.Id].ExamId);
    }

    // --- Video gates ---

    private LessonResource AddVideo(Lesson lesson)
    {
        var video = new LessonResource
        {
            TenantId = _tenantId, LessonId = lesson.Id, ResourceType = LessonResourceType.Video,
            FileName = "clip.mp4", StoredPath = "lessons/clip.mp4"
        };
        _db.Context.Add(video);
        _db.Context.SaveChanges();
        return video;
    }

    private void CompleteVideo(LessonResource video)
    {
        _db.Context.Add(new LessonResourceWatch
        {
            TenantId = _tenantId, LessonResourceId = video.Id, StudentId = _student.Id,
            WatchedSeconds = 100, DurationSeconds = 100, CompletedAtUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task UnwatchedVideos_LockLaterLessons_NotTheirOwn()
    {
        AddAttempt(AttemptStatus.Graded, 10); // quiz 1 passed, only videos can gate now
        var video = AddVideo(_lesson2);

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.False(locked.ContainsKey(_lesson2.Id)); // its own lesson stays open to watch
        Assert.Equal(LessonGateKind.Videos, locked[_lesson3.Id].Kind);
        Assert.Equal(_lesson2.Id, locked[_lesson3.Id].GateLessonId);
        Assert.Null(locked[_lesson3.Id].ExamId);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.EnsureNotLockedAsync(_student.Id, _lesson3.Id));

        CompleteVideo(video);
        locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Empty(locked);
    }

    [Fact]
    public async Task SameLessonGatingBothWays_ReportsVideosFirst()
    {
        var video = AddVideo(_lesson1); // lesson 1 now has an unpassed quiz AND an unwatched video

        var locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Equal(LessonGateKind.Videos, locked[_lesson2.Id].Kind);
        Assert.Equal(_lesson1.Id, locked[_lesson2.Id].GateLessonId);

        // Watching flips the same gate over to the quiz.
        CompleteVideo(video);
        locked = await _service.GetLockedLessonsAsync(_student.Id);
        Assert.Equal(LessonGateKind.Quiz, locked[_lesson2.Id].Kind);
        Assert.Equal(_quiz1.Id, locked[_lesson2.Id].ExamId);
    }

    [Fact]
    public async Task EnsureLessonVideosWatched_GuardsTheLessonsOwnQuiz()
    {
        var video = AddVideo(_lesson1);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.EnsureLessonVideosWatchedAsync(_student.Id, _lesson1.Id));
        await _service.EnsureLessonVideosWatchedAsync(_student.Id, _lesson2.Id); // no videos → no throw

        CompleteVideo(video);
        await _service.EnsureLessonVideosWatchedAsync(_student.Id, _lesson1.Id); // no throw
    }

    public void Dispose() => _db.Dispose();
}
