using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class LessonWatchServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _currentUser;
    private readonly LessonWatchService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly Lesson _lesson;
    private readonly LessonResource _video;
    private readonly LessonResource _pdf;

    public LessonWatchServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Math" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Algebra" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _student = new Student
        {
            TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Ali", LastName = "Ahmed",
            FirstNameAr = "علي", LastNameAr = "أحمد", EnrollmentDateUtc = _clock.UtcNow
        };
        _lesson = new Lesson { TenantId = _tenantId, CourseId = course.Id, Title = "L1", IsPublished = true };
        _video = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Video,
            FileName = "intro.mp4", StoredPath = "lessons/intro.mp4", SortOrder = 1
        };
        _pdf = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Pdf,
            FileName = "notes.pdf", StoredPath = "lessons/notes.pdf", SortOrder = 2
        };

        _db.Context.AddRange(subject, course, group, _student, _lesson, _video, _pdf);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _currentUser = new FakeCurrentUser { UserId = _student.UserId, Roles = [RoleNames.Student] };
        _service = new LessonWatchService(
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.Repo<LessonResourceWatch>(),
            _db.Repo<GroupStudent>(), _db.Repo<Student>(), _db.UnitOfWork, _currentUser, _clock);
    }

    private Task<ResourceWatchDto?> ReportAsync(double duration, double position, params (double Start, double End)[] ranges) =>
        _service.ReportProgressAsync(_video.Id, new ReportWatchProgressRequest(
            duration, position, ranges.Select(r => new WatchRange(r.Start, r.End)).ToList()));

    /// <summary>Gives the stored row a save timestamp and moves the clock, so the next report has wall-clock room.</summary>
    private void PassTime(double seconds)
    {
        var watch = _db.Context.LessonResourceWatches.Single(w => w.StudentId == _student.Id);
        watch.UpdatedAtUtc = _clock.UtcNow;
        _db.Context.SaveChanges();
        _clock.UtcNow = _clock.UtcNow.AddSeconds(seconds);
    }

    [Fact]
    public async Task FirstReport_CreatesWatch_WithPlayedCoverage()
    {
        var dto = await ReportAsync(100, 30, (0, 30));

        Assert.NotNull(dto);
        Assert.Equal(30, dto!.WatchedSeconds);
        Assert.Equal(100, dto.DurationSeconds);
        Assert.Equal(30, dto.LastPositionSeconds);
        Assert.False(dto.Completed);
    }

    [Fact]
    public async Task SeekingToTheEnd_DoesNotCountAsWatched()
    {
        // Played the first 10s, then jumped near the end and played the last 5s.
        var dto = await ReportAsync(100, 100, (0, 10), (95, 100));

        Assert.Equal(15, dto!.WatchedSeconds);
        Assert.False(dto.Completed);
    }

    [Fact]
    public async Task RewatchedIntervals_AreCountedOnce_AcrossReports()
    {
        await ReportAsync(100, 30, (0, 30));
        PassTime(60);

        var dto = await ReportAsync(100, 50, (20, 50));

        Assert.Equal(50, dto!.WatchedSeconds); // union of [0,30] and [20,50], not 60
    }

    [Fact]
    public async Task WatchingTheWholeVideo_MarksCompleted_AndStaysCompleted()
    {
        await ReportAsync(100, 40, (0, 40));
        PassTime(120);
        var dto = await ReportAsync(100, 96, (40, 96)); // 96% ≥ the 95% threshold

        Assert.True(dto!.Completed);
        var completedAt = _db.Context.LessonResourceWatches.Single().CompletedAtUtc;
        Assert.Equal(_clock.UtcNow, completedAt);

        // A later small report neither clears nor moves the completion moment.
        PassTime(60);
        var again = await ReportAsync(100, 10, (0, 10));
        Assert.True(again!.Completed);
        Assert.Equal(completedAt, _db.Context.LessonResourceWatches.Single().CompletedAtUtc);
    }

    [Fact]
    public async Task ImplausiblyFastCoverage_IsIgnored_ButPositionIsKept()
    {
        // A crafted first report claiming 500s of playback out of nowhere.
        var dto = await ReportAsync(600, 500, (0, 500));

        Assert.Equal(0, dto!.WatchedSeconds); // growth beyond the wall-clock allowance is dropped
        Assert.Equal(500, dto.LastPositionSeconds);
        Assert.False(dto.Completed);

        // With real time passing, the same coverage becomes plausible and is accepted.
        PassTime(300);
        var honest = await ReportAsync(600, 500, (0, 500));
        Assert.Equal(500, honest!.WatchedSeconds);
    }

    [Fact]
    public async Task StaffPreview_IsNotTracked()
    {
        _currentUser.Roles = [RoleNames.Teacher];

        var dto = await ReportAsync(100, 50, (0, 50));

        Assert.Null(dto);
        Assert.Empty(_db.Context.LessonResourceWatches);
    }

    [Fact]
    public async Task NonVideoResource_IsRejected()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.ReportProgressAsync(_pdf.Id, new ReportWatchProgressRequest(100, 1, [new WatchRange(0, 1)])));
    }

    [Fact]
    public async Task UnenrolledStudent_IsRejected()
    {
        var outsider = new Student
        {
            TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Omar", LastName = "Samir",
            EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.Add(outsider);
        _db.Context.SaveChanges();
        _currentUser.UserId = outsider.UserId;

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ReportAsync(100, 10, (0, 10)));
    }

    [Fact]
    public async Task LessonReport_ListsEveryAudienceStudent_WatchedOrNot()
    {
        var other = new Student
        {
            TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Sara", LastName = "Nabil",
            EnrollmentDateUtc = _clock.UtcNow
        };
        var group = _db.Context.Groups.Single();
        _db.Context.Add(other);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = other.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        // Ali watches the first half: an empty baseline report, then real time, then coverage.
        await ReportAsync(200, 0);
        PassTime(120);
        await ReportAsync(200, 100, (0, 100));

        var report = await _service.GetLessonReportAsync(_lesson.Id);

        var resource = Assert.Single(report.Resources); // only the video, not the pdf
        Assert.Equal(_video.Id, resource.ResourceId);
        Assert.Equal(2, resource.Students.Count);

        var ali = resource.Students.Single(s => s.StudentId == _student.Id);
        Assert.Equal(50, ali.WatchedPercent);
        Assert.Null(ali.CompletedAtUtc);

        var sara = resource.Students.Single(s => s.StudentId == other.Id);
        Assert.Equal(0, sara.WatchedPercent);
        Assert.Null(sara.LastWatchedAtUtc);
    }

    [Fact]
    public async Task ViewLimit_CountsSittings_BlocksWhenSpent_TeacherResetRestores()
    {
        _video.MaxViews = 2;
        _db.Context.SaveChanges();

        await _service.RegisterViewAsync(_video, _student.Id); // sitting 1
        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await _service.RegisterViewAsync(_video, _student.Id); // same sitting — no charge
        Assert.Equal(1, _db.Context.LessonResourceWatches.Single().ViewCount);

        _clock.UtcNow = _clock.UtcNow.AddMinutes(45);
        await _service.RegisterViewAsync(_video, _student.Id); // sitting 2
        Assert.Equal(2, _db.Context.LessonResourceWatches.Single().ViewCount);

        // Grant renewal inside the last sitting keeps working even at the limit…
        _clock.UtcNow = _clock.UtcNow.AddMinutes(10);
        await _service.RegisterViewAsync(_video, _student.Id);
        // …but a new sitting is refused once the budget is spent.
        _clock.UtcNow = _clock.UtcNow.AddHours(2);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.RegisterViewAsync(_video, _student.Id));

        await _service.ResetViewsAsync(_video.Id, _student.Id);
        await _service.RegisterViewAsync(_video, _student.Id); // budget restored
        Assert.Equal(1, _db.Context.LessonResourceWatches.Single().ViewCount);
    }

    [Fact]
    public async Task ResetViews_KeepsWatchProgress()
    {
        await ReportAsync(100, 40, (0, 40));
        await _service.RegisterViewAsync(_video, _student.Id);

        await _service.ResetViewsAsync(_video.Id, _student.Id);

        var watch = _db.Context.LessonResourceWatches.Single();
        Assert.Equal(0, watch.ViewCount);
        Assert.Null(watch.LastViewAtUtc);
        Assert.Equal(40, watch.WatchedSeconds); // coverage survives the reset
    }

    [Fact]
    public async Task MarkWatched_CreatesCompletedRow_Idempotently()
    {
        await _service.MarkWatchedAsync(_video.Id, _student.Id);

        var completedAt = _db.Context.LessonResourceWatches.Single().CompletedAtUtc;
        Assert.Equal(_clock.UtcNow, completedAt);

        // Marking again (or a later real report) never moves or clears the completion.
        _clock.UtcNow = _clock.UtcNow.AddMinutes(10);
        await _service.MarkWatchedAsync(_video.Id, _student.Id);
        Assert.Equal(completedAt, _db.Context.LessonResourceWatches.Single().CompletedAtUtc);

        var dto = await ReportAsync(100, 10, (0, 10));
        Assert.True(dto!.Completed);
        Assert.Equal(completedAt, _db.Context.LessonResourceWatches.Single().CompletedAtUtc);
    }

    [Fact]
    public async Task MarkLessonWatched_CreditsVideosOnly_AndKeepsEarnedProgress()
    {
        // Partial real progress first: the credit must complete it without touching coverage.
        await ReportAsync(100, 40, (0, 40));

        await _service.MarkLessonWatchedAsync(_lesson.Id, [_student.Id]);

        var watch = _db.Context.LessonResourceWatches.Single(); // the pdf gets no row
        Assert.Equal(_video.Id, watch.LessonResourceId);
        Assert.Equal(_clock.UtcNow, watch.CompletedAtUtc);
        Assert.Equal(40, watch.WatchedSeconds);

        // Crediting again later (a re-scan, a re-saved sheet) never moves the moment.
        var completedAt = watch.CompletedAtUtc;
        _clock.UtcNow = _clock.UtcNow.AddHours(1);
        await _service.MarkLessonWatchedAsync(_lesson.Id, [_student.Id, _student.Id]);
        Assert.Equal(completedAt, _db.Context.LessonResourceWatches.Single().CompletedAtUtc);
    }

    [Fact]
    public async Task MarkWatched_RejectsNonVideos_AndUnknownStudents()
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.MarkWatchedAsync(_pdf.Id, _student.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.MarkWatchedAsync(_video.Id, Guid.NewGuid()));
        Assert.Empty(_db.Context.LessonResourceWatches);
    }

    [Fact]
    public void MergeRanges_UnionsOverlapsAndClampsToDuration()
    {
        var merged = LessonWatchService.MergeRanges(
            [new WatchRange(0, 10), new WatchRange(9, 20)],
            [new WatchRange(19.5, 30), new WatchRange(50, 999)],
            duration: 60);

        Assert.Equal(2, merged.Count);
        Assert.Equal(0, merged[0].Start);
        Assert.Equal(30, merged[0].End);
        Assert.Equal(50, merged[1].Start);
        Assert.Equal(60, merged[1].End);
    }

    public void Dispose() => _db.Dispose();
}
