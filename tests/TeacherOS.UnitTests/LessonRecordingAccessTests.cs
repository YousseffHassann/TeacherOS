using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// A saved live-lesson recording lives at the streaming provider, but must behave like any
/// other lesson video: the same grant, the same rules, the same view budget.
/// </summary>
public class LessonRecordingAccessTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _user;
    private readonly FakeLiveStreamGateway _gateway = new();
    private readonly FakeStreamTokenService _tokens = new();
    private readonly FakeFileStorage _storage = new();
    private readonly FakeObjectStorage _objects = new();
    private readonly LessonResourceService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly Lesson _lesson;
    private readonly LessonResource _recording;
    private readonly LessonResource _upload;

    private sealed class NoPdfConverter : IDocumentPdfConverter
    {
        public bool CanConvert(string extension) => false;
        public Task<Stream?> ConvertToPdfAsync(Stream source, string extension, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(null);
    }

    public LessonRecordingAccessTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Math" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Algebra" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _student = NewStudent("Ali");
        _lesson = new Lesson { TenantId = _tenantId, CourseId = course.Id, Title = "L1", IsPublished = true };
        _recording = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Video,
            FileName = "Live lesson recording", StreamVideoId = "vid-1", SortOrder = 1
        };
        _upload = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Video,
            FileName = "intro.mp4", StoredPath = "lessons/intro.mp4", SortOrder = 2
        };
        _storage.Files[_upload.StoredPath] = [1, 2, 3];

        _db.Context.AddRange(subject, course, group, _student, _lesson, _recording, _upload);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = _student.UserId, Roles = [RoleNames.Student] };
        var payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            _user, _clock, new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
        var gates = new LessonGateService(
            _db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _clock);
        var entitlements = TestEntitlements.Create(_db, _clock, payments, gates);
        var watch = new LessonWatchService(
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.Repo<LessonResourceWatch>(),
            entitlements, _db.Repo<Student>(), _db.UnitOfWork, _user, _clock);
        var access = new LessonAccessService(_db.Repo<Student>(), entitlements, _user);

        _service = new LessonResourceService(
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.UnitOfWork,
            _storage, _objects, new NoPdfConverter(), _tokens, _user, access, watch, _gateway,
            Options.Create(new AppOptions()), NullLogger<LessonResourceService>.Instance);
    }

    private Student NewStudent(string firstName) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Test",
        EnrollmentDateUtc = _clock.UtcNow
    };

    private void AsTeacher()
    {
        _user.UserId = Guid.NewGuid();
        _user.Roles = [RoleNames.Teacher];
    }

    [Fact]
    public async Task Grant_ForARecording_IsASignedProviderUrl_NotALocalStream()
    {
        var grant = await _service.GrantAccessAsync(_recording.Id);

        Assert.True(grant.Hls);
        // The default 24h grant is trimmed to what the provider accepts for a signed URL.
        Assert.Equal(FakeLiveStreamGateway.PlaybackUrlFor("vid-1", TimeSpan.FromHours(23)), grant.StreamUrl);
        Assert.Equal(23 * 3600, grant.ExpiresInSeconds);
        Assert.Empty(_tokens.Issued);
    }

    [Fact]
    public async Task Grant_ForAnUpload_StillStreamsFromThisApi()
    {
        var grant = await _service.GrantAccessAsync(_upload.Id);

        Assert.False(grant.Hls);
        Assert.StartsWith($"/api/v1/lessons/resources/{_upload.Id}/stream?token=", grant.StreamUrl);
        Assert.Single(_tokens.Issued);
    }

    [Fact]
    public async Task Grant_ForARecording_SpendsViews_AndStopsAtTheLimit()
    {
        _recording.MaxViews = 1;
        _db.Context.SaveChanges();

        await _service.GrantAccessAsync(_recording.Id);
        Assert.Equal(1, _db.Context.LessonResourceWatches.Single().ViewCount);

        _clock.UtcNow = _clock.UtcNow.AddHours(2); // a new sitting
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GrantAccessAsync(_recording.Id));
    }

    [Fact]
    public async Task Grant_ForARecording_IsRefused_OutsideTheLessonsAudience()
    {
        var outsider = NewStudent("Omar");
        _db.Context.Add(outsider);
        _db.Context.SaveChanges();
        _user.UserId = outsider.UserId;

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GrantAccessAsync(_recording.Id));
    }

    [Fact]
    public async Task Grant_ForARecording_IsRefused_WhileTheLessonIsADraft_ButNotForStaff()
    {
        _lesson.IsPublished = false;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GrantAccessAsync(_recording.Id));

        AsTeacher();
        Assert.True((await _service.GrantAccessAsync(_recording.Id)).Hls);
        Assert.Empty(_db.Context.LessonResourceWatches); // staff previews spend no views
    }

    [Fact]
    public async Task Delete_ARecording_AlsoDeletesItAtTheProvider()
    {
        AsTeacher();

        await _service.DeleteAsync(_lesson.Id, _recording.Id);

        Assert.Equal(new[] { "vid-1" }, _gateway.DeletedVideos);
        Assert.DoesNotContain(_db.Context.LessonResources, r => r.Id == _recording.Id);
    }

    [Fact]
    public async Task Delete_ARecording_DuringAProviderOutage_StillRemovesItFromTheLesson()
    {
        AsTeacher();
        _gateway.Unreachable = true;

        await _service.DeleteAsync(_lesson.Id, _recording.Id);

        Assert.DoesNotContain(_db.Context.LessonResources, r => r.Id == _recording.Id);
    }

    [Fact]
    public async Task Delete_AnUpload_DoesNotTouchTheProvider()
    {
        AsTeacher();

        await _service.DeleteAsync(_lesson.Id, _upload.Id);

        Assert.Empty(_gateway.DeletedVideos);
        Assert.Contains("lessons/intro.mp4", _storage.Deleted);
    }

    [Theory]
    [InlineData(800L * 1024 * 1024)]
    [InlineData(3L * 1024 * 1024 * 1024)]
    public async Task Upload_AcceptsLargeFileLength_AndPreserves64BitSize(long length)
    {
        AsTeacher();
        // Exercise metadata validation without allocating gigabytes in the fake storage.
        using var content = new MemoryStream([1, 2, 3]);
        var resource = await _service.UploadAsync(_lesson.Id,
            new FileUpload(content, "large.mp4", "video/mp4", length));

        Assert.Equal(length, resource.FileSizeBytes);
        Assert.Contains(_db.Context.LessonResources, r => r.Id == resource.Id && r.FileSizeBytes == length);
    }

    [Fact]
    public async Task Upload_Over3GiB_RejectsBeforeWritingStorage()
    {
        AsTeacher();
        var filesBefore = _storage.Files.Count;
        using var content = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(_lesson.Id,
            new FileUpload(content, "large.mp4", "video/mp4", 3L * 1024 * 1024 * 1024 + 1)));
        Assert.Equal(filesBefore, _storage.Files.Count);
    }

    // --- Videos in object storage (Cloudflare R2) ---

    private async Task<LessonResource> UploadToBucketAsync(string fileName = "lecture.mp4")
    {
        AsTeacher();
        _objects.IsConfigured = true;
        using var content = new MemoryStream([1, 2, 3]);
        var dto = await _service.UploadAsync(_lesson.Id, new FileUpload(content, fileName, "application/octet-stream", 3));
        return _db.Context.LessonResources.Single(r => r.Id == dto.Id);
    }

    [Fact]
    public async Task Upload_AVideo_GoesToTheBucket_NotToLocalDisk_WhenOneIsConfigured()
    {
        var filesBefore = _storage.Files.Count;

        var video = await UploadToBucketAsync();

        Assert.Null(video.StoredPath);
        Assert.NotNull(video.ObjectStorageKey);
        var stored = _objects.Objects[video.ObjectStorageKey];
        Assert.Equal(new byte[] { 1, 2, 3 }, stored.Bytes);
        Assert.Equal(3, stored.Length);
        Assert.Equal("video/mp4", stored.ContentType); // the trusted mapping, not the client's header
        Assert.Equal(filesBefore, _storage.Files.Count);
    }

    [Fact]
    public async Task Upload_AVideo_StaysOnLocalDisk_WhileNoBucketIsConfigured()
    {
        AsTeacher();
        using var content = new MemoryStream([1, 2, 3]);
        var dto = await _service.UploadAsync(_lesson.Id, new FileUpload(content, "lecture.mp4", null, 3));

        var video = _db.Context.LessonResources.Single(r => r.Id == dto.Id);
        Assert.NotNull(video.StoredPath);
        Assert.Null(video.ObjectStorageKey);
        Assert.Empty(_objects.Objects);
    }

    [Fact]
    public async Task Upload_APdf_StaysOnLocalDisk_EvenWithABucket()
    {
        var pdf = await UploadToBucketAsync("notes.pdf");

        Assert.NotNull(pdf.StoredPath);
        Assert.Null(pdf.ObjectStorageKey);
        Assert.Empty(_objects.Objects);
    }

    [Fact]
    public async Task Stream_OfABucketVideo_RedirectsToAUrlSignedForTheGrantLifetime()
    {
        var video = await UploadToBucketAsync();

        // The grant is the same local, token-guarded door as for a file on disk…
        var grant = await _service.GrantAccessAsync(video.Id);
        Assert.False(grant.Hls);
        Assert.StartsWith($"/api/v1/lessons/resources/{video.Id}/stream?token=", grant.StreamUrl);

        // …and only a valid token turns into a signed bucket URL.
        var stream = await _service.OpenStreamAsync(video.Id, FakeStreamTokenService.TokenFor(video.Id));
        Assert.Empty(stream.PhysicalPath);
        Assert.Equal(FakeObjectStorage.ReadUrlFor(video.ObjectStorageKey!, TimeSpan.FromHours(24)), stream.RedirectUrl);
        Assert.Equal("video/mp4", stream.ContentType);
    }

    [Fact]
    public async Task Stream_OfAVideoAtARelayOnlyProvider_HandsBackTheKeyToRelay_NotAUrl()
    {
        var video = await UploadToBucketAsync();
        _objects.SignsUrls = false; // TeraBox: no signed per-viewer URLs

        var stream = await _service.OpenStreamAsync(video.Id, FakeStreamTokenService.TokenFor(video.Id));

        Assert.Null(stream.RedirectUrl);
        Assert.Equal(video.ObjectStorageKey, stream.ObjectKey);
        Assert.Equal("video/mp4", stream.ContentType);
    }

    [Fact]
    public async Task Stream_OfABucketVideo_IsNotFound_OnceItsProviderIsSwitchedOff()
    {
        var video = await UploadToBucketAsync();
        _objects.IsConfigured = false;

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.OpenStreamAsync(video.Id, FakeStreamTokenService.TokenFor(video.Id)));
    }

    [Fact]
    public async Task Stream_OfABucketVideo_IsRefused_WithoutAValidToken()
    {
        var video = await UploadToBucketAsync();

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _service.OpenStreamAsync(video.Id, "forged"));
    }

    [Fact]
    public async Task Stream_OfAFileOnDisk_IsUnchangedByABucket()
    {
        _objects.IsConfigured = true;

        var stream = await _service.OpenStreamAsync(_upload.Id, FakeStreamTokenService.TokenFor(_upload.Id));

        Assert.Equal("/fake-storage/lessons/intro.mp4", stream.PhysicalPath);
        Assert.Null(stream.RedirectUrl);
    }

    [Fact]
    public async Task Delete_ABucketVideo_AlsoDeletesTheObject()
    {
        var video = await UploadToBucketAsync();
        var key = video.ObjectStorageKey!;

        await _service.DeleteAsync(_lesson.Id, video.Id);

        Assert.Equal(new[] { key }, _objects.Deleted);
        Assert.DoesNotContain(_db.Context.LessonResources, r => r.Id == video.Id);
    }

    [Fact]
    public async Task Delete_ABucketVideo_DuringABucketOutage_StillRemovesItFromTheLesson()
    {
        var video = await UploadToBucketAsync();
        _objects.Unreachable = true;

        await _service.DeleteAsync(_lesson.Id, video.Id);

        Assert.DoesNotContain(_db.Context.LessonResources, r => r.Id == video.Id);
    }

    public void Dispose() => _db.Dispose();
}
