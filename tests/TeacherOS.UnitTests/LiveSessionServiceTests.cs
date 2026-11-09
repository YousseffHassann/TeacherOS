using Microsoft.Extensions.Logging.Abstractions;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

public class LiveSessionServiceTests : IDisposable
{
    private const string YouTubeLink = "https://www.youtube.com/live/dQw4w9WgXcQ";

    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _user;
    private readonly FakeLiveStreamGateway _gateway = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly LiveSessionService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _teacherUserId = Guid.NewGuid();
    private readonly Tenant _tenant;
    private readonly Group _group;
    private readonly Student _ali;
    private readonly Student _mona;
    private readonly Lesson _lesson;
    private readonly LessonResource _uploadedVideo;

    public LiveSessionServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = _teacherUserId, Roles = [RoleNames.Teacher] };

        _tenant = new Tenant { Id = _tenantId, Name = "Center", Slug = "center", ProtectedLiveEnabled = true };
        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Physics 11" };
        _group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _ali = NewStudent("Ali");
        _mona = NewStudent("Mona");
        _lesson = new Lesson
        {
            TenantId = _tenantId, CourseId = course.Id, Title = "Waves", IsPublished = true,
            LessonDateUtc = _clock.UtcNow.Date
        };
        _uploadedVideo = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Video,
            FileName = "intro.mp4", StoredPath = "lessons/intro.mp4", SortOrder = 1
        };

        _db.Context.AddRange(_tenant, subject, course, _group, _ali, _mona, _lesson, _uploadedVideo);
        foreach (var student in new[] { _ali, _mona })
            _db.Context.GroupStudents.Add(new GroupStudent { GroupId = _group.Id, StudentId = student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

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
        var qrCodes = new StudentQrCodeService(
            _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.Repo<Group>(), _db.UnitOfWork,
            new QrCoderImageGenerator(), payments,
            new CenterBrandingService(
                _db.Repo<Tenant>(), _user, new FakeFileStorage(), new FakeStreamTokenService(), TestImageUrls.Create(), _db.UnitOfWork),
            _clock);
        var attendance = new AttendanceService(
            _db.Repo<AttendanceSession>(), _db.Repo<AttendanceRecord>(),
            _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.UnitOfWork,
            qrCodes, _notifications, payments, watch, _user, _clock,
            new TeacherOS.Application.Notifications.WhatsAppContactsBuilder(
                _db.Repo<Student>(),
                _db.Repo<TeacherOS.Domain.Parents.StudentParent>(),
                _db.Repo<TeacherOS.Domain.Parents.Parent>(),
                _db.Repo<TeacherOS.Domain.Tenancy.Tenant>(),
                Microsoft.Extensions.Options.Options.Create(new AppOptions())),
            new CreateAttendanceSessionRequestValidator(),
            _db.Repo<Lesson>(), _db.Repo<Student>(), entitlements);

        _service = new LiveSessionService(
            _db.Repo<LiveSession>(), _db.Repo<LiveSessionViewer>(), _db.Repo<LiveChannel>(),
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.Repo<GroupStudent>(),
            _db.Repo<Student>(), _db.Repo<Tenant>(), _db.UnitOfWork,
            _gateway, access, gates, entitlements, watch, attendance, payments, _notifications,
            _user, _clock, NullLogger<LiveSessionService>.Instance);
    }

    private Student NewStudent(string firstName) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Test",
        EnrollmentDateUtc = _clock.UtcNow
    };

    private void AsTeacher()
    {
        _user.UserId = _teacherUserId;
        _user.Roles = [RoleNames.Teacher];
    }

    private void AsStudent(Student student)
    {
        _user.UserId = student.UserId;
        _user.Roles = [RoleNames.Student];
    }

    private Task<LiveSessionDto> StartYouTubeAsync()
    {
        AsTeacher();
        return _service.StartAsync(_lesson.Id, new StartLiveSessionRequest(LiveProvider.YouTube, YouTubeLink));
    }

    private Task<LiveSessionDto> StartProtectedAsync()
    {
        AsTeacher();
        return _service.StartAsync(_lesson.Id, new StartLiveSessionRequest(LiveProvider.Cloudflare));
    }

    private async Task JoinAsync(Guid sessionId, params Student[] students)
    {
        foreach (var student in students)
        {
            AsStudent(student);
            await _service.JoinAsync(sessionId);
        }
    }

    /// <summary>Lets the session run, with the given students' players reporting every 30 seconds.</summary>
    private async Task RunAsync(Guid sessionId, double minutes, params Student[] watching)
    {
        for (var tick = 0; tick < minutes * 2; tick++)
        {
            _clock.UtcNow = _clock.UtcNow.AddSeconds(30);
            foreach (var student in watching)
            {
                AsStudent(student);
                await _service.HeartbeatAsync(sessionId);
            }
        }
    }

    private Task<LiveSessionDto> EndAsync(Guid sessionId)
    {
        AsTeacher();
        return _service.EndAsync(sessionId);
    }

    // --- Starting ---

    [Fact]
    public async Task Start_YouTube_GoesLive_AndTellsTheLessonsStudents()
    {
        var session = await StartYouTubeAsync();

        Assert.Equal(LiveSessionStatus.Live, session.Status);
        Assert.Equal(LiveProvider.YouTube, session.Provider);
        Assert.Null(session.RecordingStatus);
        var alert = Assert.Single(_notifications.LiveLessonAlerts);
        Assert.Equal(_lesson.Id, alert.LessonId);
        Assert.Equal("Waves", alert.LessonTitle);
        Assert.Equal(new[] { _ali.Id, _mona.Id }.Order(), alert.StudentIds.Order());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a link")]
    [InlineData("https://vimeo.com/123456")]
    [InlineData("https://youtube.com.evil.example/live/abc")]
    public async Task Start_YouTube_NeedsAYouTubeLink(string? link)
    {
        AsTeacher();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.StartAsync(_lesson.Id, new StartLiveSessionRequest(LiveProvider.YouTube, link)));
        Assert.Empty(_db.Context.LiveSessions);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("http://m.youtube.com/live/dQw4w9WgXcQ", "https://m.youtube.com/live/dQw4w9WgXcQ")]
    [InlineData("  https://youtu.be/dQw4w9WgXcQ  ", "https://youtu.be/dQw4w9WgXcQ")]
    public void NormalizeYouTubeUrl_AcceptsYouTubeHosts_AsHttps(string pasted, string expected) =>
        Assert.Equal(expected, LiveSessionService.NormalizeYouTubeUrl(pasted));

    [Fact]
    public async Task Start_RefusesADraftLesson()
    {
        _lesson.IsPublished = false;
        _db.Context.SaveChanges();
        AsTeacher();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.StartAsync(_lesson.Id, new StartLiveSessionRequest(LiveProvider.YouTube, YouTubeLink)));
        Assert.Empty(_notifications.LiveLessonAlerts);
    }

    [Fact]
    public async Task Start_RefusesALessonThatIsAlreadyLive()
    {
        await StartYouTubeAsync();

        await Assert.ThrowsAsync<ConflictException>(StartYouTubeAsync);
        Assert.Single(_db.Context.LiveSessions);
    }

    [Fact]
    public async Task Start_Protected_IsRefused_UnlessThePlatformEnabledItForTheCenter()
    {
        _tenant.ProtectedLiveEnabled = false;
        _db.Context.SaveChanges();
        AsTeacher();

        Assert.False((await _service.GetOptionsAsync()).ProtectedAvailable);
        await Assert.ThrowsAsync<ForbiddenAccessException>(StartProtectedAsync);
        Assert.Empty(_gateway.CreatedInputs);
    }

    [Fact]
    public async Task Start_Protected_IsRefused_WhileTheProviderIsNotConfigured()
    {
        _gateway.IsConfigured = false;
        AsTeacher();

        Assert.False((await _service.GetOptionsAsync()).ProtectedAvailable);
        await Assert.ThrowsAsync<ForbiddenAccessException>(StartProtectedAsync);
    }

    [Fact]
    public async Task Start_Protected_ProviderOutage_IsAReadableRefusal_NotACrash()
    {
        _gateway.Unreachable = true;

        await Assert.ThrowsAsync<ConflictException>(StartProtectedAsync);
        Assert.Empty(_db.Context.LiveSessions);
    }

    [Fact]
    public async Task Protected_HostKeepsOneInput_OpenOnlyWhileASessionRuns()
    {
        var first = await StartProtectedAsync();
        var input = Assert.Single(_gateway.CreatedInputs);
        Assert.True(_gateway.InputEnabled[input]);

        AsTeacher();
        var ingest = await _service.GetIngestAsync(first.Id);
        Assert.Equal($"key-{input}", ingest.StreamKey);

        await EndAsync(first.Id);
        Assert.False(_gateway.InputEnabled[input]);

        await StartProtectedAsync();
        Assert.Single(_gateway.CreatedInputs); // the same input, re-opened
        Assert.True(_gateway.InputEnabled[input]);
    }

    // --- Joining ---

    [Fact]
    public async Task Join_Student_GetsTheStream_AndIsCountedAsWatching()
    {
        var session = await StartYouTubeAsync();

        AsStudent(_ali);
        var playback = await _service.JoinAsync(session.Id);

        Assert.Equal(YouTubeLink, playback.Url);
        Assert.Equal(0, playback.ExpiresInSeconds);
        AsTeacher();
        Assert.Equal(1, (await _service.GetForLessonAsync(_lesson.Id))!.ViewerCount);
    }

    [Fact]
    public async Task Join_Protected_ReturnsASignedUrlForTheHostsInput()
    {
        var session = await StartProtectedAsync();

        AsStudent(_ali);
        var playback = await _service.JoinAsync(session.Id);

        Assert.Equal(LiveProvider.Cloudflare, playback.Provider);
        Assert.StartsWith($"https://stream.test/{_gateway.CreatedInputs[0]}/", playback.Url);
        Assert.True(playback.ExpiresInSeconds > 0);
    }

    [Fact]
    public async Task Join_Staff_PreviewIsNotAViewer()
    {
        var session = await StartYouTubeAsync();

        await _service.JoinAsync(session.Id);
        await _service.HeartbeatAsync(session.Id);

        Assert.Empty(_db.Context.LiveSessionViewers);
    }

    [Fact]
    public async Task Join_RefusesAStudentOutsideTheLessonsAudience()
    {
        var outsider = NewStudent("Omar");
        _db.Context.Add(outsider);
        _db.Context.SaveChanges();
        var session = await StartYouTubeAsync();

        AsStudent(outsider);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.JoinAsync(session.Id));
        Assert.Empty(_db.Context.LiveSessionViewers);
    }

    [Fact]
    public async Task Join_RefusesAStudentWhoseFeesLapsed()
    {
        // Last paid two months ago with no plan: covered for one month, lapsed since.
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId, StudentId = _ali.Id, Amount = 200, PaymentDateUtc = _clock.UtcNow.AddMonths(-2)
        });
        // The lesson is dated inside the paid month, so its files stay open to him —
        // but a broadcast happening today is a session he has not paid for.
        _lesson.LessonDateUtc = _clock.UtcNow.AddMonths(-2).AddDays(3);
        _db.Context.SaveChanges();
        var session = await StartYouTubeAsync();

        AsStudent(_ali);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.JoinAsync(session.Id));

        AsStudent(_mona);
        Assert.NotNull(await _service.JoinAsync(session.Id));
    }

    [Fact]
    public async Task Join_IsRefused_OnceTheSessionEnded()
    {
        var session = await StartYouTubeAsync();
        await EndAsync(session.Id);

        AsStudent(_ali);
        await Assert.ThrowsAsync<ConflictException>(() => _service.JoinAsync(session.Id));
    }

    // --- Presence ---

    [Fact]
    public async Task Heartbeat_CreditsWallClockTime_ButNotTimeAway()
    {
        var session = await StartYouTubeAsync();
        await JoinAsync(session.Id, _ali);

        await RunAsync(session.Id, 1, _ali);
        Assert.Equal(60, _db.Context.LiveSessionViewers.Single().WatchedSeconds);

        // Ten silent minutes (tab closed), then back: the gap is not watching.
        _clock.UtcNow = _clock.UtcNow.AddMinutes(10);
        AsStudent(_ali);
        var back = await _service.HeartbeatAsync(session.Id);
        Assert.Equal(60, back.WatchedSeconds);

        await RunAsync(session.Id, 1, _ali);
        Assert.Equal(120, _db.Context.LiveSessionViewers.Single().WatchedSeconds);
    }

    [Fact]
    public async Task Heartbeat_WithoutJoining_IsRefused()
    {
        var session = await StartYouTubeAsync();

        AsStudent(_ali);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.HeartbeatAsync(session.Id));
    }

    [Fact]
    public async Task Heartbeat_TellsThePlayerTheSessionEnded_AndStopsCounting()
    {
        var session = await StartYouTubeAsync();
        await JoinAsync(session.Id, _ali);
        await RunAsync(session.Id, 1, _ali);
        await EndAsync(session.Id);

        _clock.UtcNow = _clock.UtcNow.AddSeconds(30);
        AsStudent(_ali);
        var beat = await _service.HeartbeatAsync(session.Id);

        Assert.Equal(LiveSessionStatus.Ended, beat.Status);
        Assert.Equal(60, beat.WatchedSeconds);
    }

    [Theory]
    [InlineData(5400, 5300, 2650)]  // a 90-minute class: half of it
    [InlineData(18000, 5400, 2700)] // left open for 5 hours: half of what was really watched
    [InlineData(3600, 100, 300)]    // nobody stayed long: still at least five minutes
    [InlineData(60, 60, 30)]        // shorter than the minimum: half the session
    public void RequiredSeconds_IsHalfTheSessionThatWasActuallyHeld(double session, double longest, double expected) =>
        Assert.Equal(expected, LiveSessionService.RequiredSeconds(session, longest));

    // --- Ending ---

    [Fact]
    public async Task End_YouTube_SavesTheLinkToTheLessonsMaterials()
    {
        var session = await StartYouTubeAsync();

        var ended = await EndAsync(session.Id);

        Assert.Equal(LiveSessionStatus.Ended, ended.Status);
        Assert.Equal(LiveRecordingStatus.Saved, ended.RecordingStatus);
        var link = _db.Context.LessonResources.Single(r => r.ResourceType == LessonResourceType.Link);
        Assert.Equal(YouTubeLink, link.ExternalUrl);
        Assert.Equal(_lesson.Id, link.LessonId);
        Assert.Equal(2, link.SortOrder); // after the uploaded video
        Assert.Equal(link.Id, _db.Context.LiveSessions.Single().RecordingResourceId);
    }

    [Fact]
    public async Task End_Twice_EndsOnce()
    {
        var session = await StartYouTubeAsync();

        await EndAsync(session.Id);
        await EndAsync(session.Id);

        Assert.Single(_db.Context.LessonResources, r => r.ResourceType == LessonResourceType.Link);
    }

    [Fact]
    public async Task End_MarksPresent_OnlyTheStudentsWhoFollowedTheSession()
    {
        var session = await StartYouTubeAsync();
        await JoinAsync(session.Id, _ali, _mona);
        await RunAsync(session.Id, 2, _ali, _mona);  // Mona leaves after two minutes
        await RunAsync(session.Id, 38, _ali);        // Ali stays forty
        await RunAsync(session.Id, 20);              // the teacher wraps up; an hour in all

        var ended = await EndAsync(session.Id);

        Assert.Equal(2, ended.ViewerCount);
        Assert.Equal(1, ended.AttendedCount);

        var record = Assert.Single(_db.Context.AttendanceRecords);
        Assert.Equal(_ali.Id, record.StudentId);
        Assert.Equal(AttendanceStatus.Present, record.Status);
        Assert.Equal(CheckinMethod.Online, record.Method);
        var sheet = _db.Context.AttendanceSessions.Single();
        Assert.Equal(_group.Id, sheet.GroupId);
        Assert.Equal(_lesson.Id, sheet.LessonId);

        // Present means the lesson's videos count as watched — for Ali only.
        var credited = Assert.Single(_db.Context.LessonResourceWatches);
        Assert.Equal(_ali.Id, credited.StudentId);
        Assert.Equal(_uploadedVideo.Id, credited.LessonResourceId);
        Assert.NotNull(credited.CompletedAtUtc);
    }

    [Fact]
    public async Task End_OpeningTheStreamForAMoment_IsNotAttendance()
    {
        var session = await StartYouTubeAsync();
        await JoinAsync(session.Id, _ali);
        await RunAsync(session.Id, 1, _ali);
        await RunAsync(session.Id, 59);

        var ended = await EndAsync(session.Id);

        Assert.Equal(0, ended.AttendedCount);
        Assert.Empty(_db.Context.AttendanceRecords);
        Assert.Empty(_db.Context.LessonResourceWatches);
    }

    // --- Protected recordings ---

    [Fact]
    public async Task Protected_RecordingThatFinishesLater_BecomesALessonVideo_CreditedToAttendees()
    {
        var session = await StartProtectedAsync();
        var broadcastStart = _clock.UtcNow.AddMinutes(1);
        await JoinAsync(session.Id, _ali);
        await RunAsync(session.Id, 30, _ali);
        _gateway.Recordings.Add(new LiveRecording("vid-1", IsReady: false, IsLive: true, 0, broadcastStart));

        var ended = await EndAsync(session.Id);
        Assert.Equal(LiveRecordingStatus.Pending, ended.RecordingStatus);
        Assert.DoesNotContain(_db.Context.LessonResources, r => r.StreamVideoId != null);

        // The provider finishes the recording a little after the broadcast stops.
        _gateway.Recordings[0] = new LiveRecording("vid-1", IsReady: true, IsLive: false, 1740, broadcastStart);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(30);
        AsTeacher();
        var later = await _service.GetForLessonAsync(_lesson.Id);

        Assert.Equal(LiveRecordingStatus.Saved, later!.RecordingStatus);
        var recording = _db.Context.LessonResources.Single(r => r.StreamVideoId == "vid-1");
        Assert.Equal(LessonResourceType.Video, recording.ResourceType);
        Assert.Null(recording.StoredPath);
        Assert.Equal(_lesson.Id, recording.LessonId);
        Assert.Equal(new[] { "vid-1" }, _gateway.ProtectedVideos);
        Assert.Equal(recording.Id, _db.Context.LiveSessions.Single().RecordingResourceId);

        // Ali sat the class, so its recording must not stand between him and the next lesson.
        Assert.Contains(_db.Context.LessonResourceWatches, w =>
            w.StudentId == _ali.Id && w.LessonResourceId == recording.Id && w.CompletedAtUtc != null);
        Assert.DoesNotContain(_db.Context.LessonResourceWatches, w => w.StudentId == _mona.Id);

        // Asking again finds nothing new to save.
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await _service.SyncRecordingAsync(session.Id);
        Assert.Single(_db.Context.LessonResources, r => r.StreamVideoId != null);
    }

    [Fact]
    public async Task Protected_ABroadcastThatDroppedAndResumed_IsSavedAsNumberedParts()
    {
        var session = await StartProtectedAsync();
        var start = _clock.UtcNow;
        await RunAsync(session.Id, 40);
        _gateway.Recordings.Add(new LiveRecording("vid-2", true, false, 900, start.AddMinutes(20)));
        _gateway.Recordings.Add(new LiveRecording("vid-1", true, false, 900, start.AddMinutes(1)));

        var ended = await EndAsync(session.Id);

        Assert.Equal(LiveRecordingStatus.Saved, ended.RecordingStatus);
        var parts = _db.Context.LessonResources.Where(r => r.StreamVideoId != null).OrderBy(r => r.SortOrder).ToList();
        Assert.Equal(new[] { "vid-1", "vid-2" }, parts.Select(p => p.StreamVideoId));
        Assert.EndsWith("(2)", parts[1].FileName);
        Assert.DoesNotContain("(", parts[0].FileName);
    }

    [Fact]
    public async Task Protected_NothingBroadcast_EndsWithNoRecording_AndIgnoresOlderOnes()
    {
        // A recording from an earlier session on the same input is not this session's.
        _gateway.Recordings.Add(new LiveRecording("old", true, false, 600, _clock.UtcNow.AddDays(-1)));
        var session = await StartProtectedAsync();
        await RunAsync(session.Id, 5);

        var ended = await EndAsync(session.Id);
        Assert.Equal(LiveRecordingStatus.Pending, ended.RecordingStatus); // it might still appear

        _clock.UtcNow = _clock.UtcNow.AddMinutes(11);
        AsTeacher();
        var later = await _service.GetForLessonAsync(_lesson.Id);

        Assert.Equal(LiveRecordingStatus.Unavailable, later!.RecordingStatus);
        Assert.DoesNotContain(_db.Context.LessonResources, r => r.StreamVideoId != null);
    }

    [Fact]
    public async Task Protected_ProviderOutageAtTheEnd_StillEndsTheSession_AndRetriesLater()
    {
        var session = await StartProtectedAsync();
        var start = _clock.UtcNow;
        await RunAsync(session.Id, 10);
        _gateway.Recordings.Add(new LiveRecording("vid-1", true, false, 540, start.AddMinutes(1)));
        _gateway.Unreachable = true;

        var ended = await EndAsync(session.Id);
        Assert.Equal(LiveSessionStatus.Ended, ended.Status);
        Assert.Equal(LiveRecordingStatus.Pending, ended.RecordingStatus);

        _gateway.Unreachable = false;
        await _service.SyncRecordingAsync(session.Id);

        Assert.Equal(LiveRecordingStatus.Saved, _db.Context.LiveSessions.Single().RecordingStatus);
    }

    // --- What students see ---

    [Fact]
    public async Task Student_SeesARunningBroadcast_AndNothingOnceItEnded()
    {
        AsStudent(_ali);
        Assert.Null(await _service.GetForLessonAsync(_lesson.Id));
        Assert.Empty(await _service.GetMyLiveNowAsync());

        var session = await StartYouTubeAsync();

        AsStudent(_ali);
        var seen = await _service.GetForLessonAsync(_lesson.Id);
        Assert.Equal(session.Id, seen!.Id);
        Assert.Null(seen.ViewerCount); // staff-only figures stay with staff
        var now = Assert.Single(await _service.GetMyLiveNowAsync());
        Assert.Equal((_lesson.Id, "Waves", "Physics 11"), (now.LessonId, now.LessonTitle, now.CourseTitle));

        await EndAsync(session.Id);

        AsStudent(_ali);
        Assert.Null(await _service.GetForLessonAsync(_lesson.Id));
        Assert.Empty(await _service.GetMyLiveNowAsync());
    }

    [Fact]
    public async Task Student_IsNotOfferedABroadcast_OfALessonTheyAreNotIn()
    {
        var outsider = NewStudent("Omar");
        _db.Context.Add(outsider);
        _db.Context.SaveChanges();
        await StartYouTubeAsync();

        AsStudent(outsider);
        Assert.Empty(await _service.GetMyLiveNowAsync());
    }

    public void Dispose() => _db.Dispose();
}
