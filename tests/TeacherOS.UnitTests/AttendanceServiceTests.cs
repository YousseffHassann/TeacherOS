using TeacherOS.Application.Attendance;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Students;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

public class AttendanceServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly AttendanceService _service;
    private readonly StudentQrCodeService _qrService;
    private readonly PaymentService _payments;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Group _group;
    private readonly List<Student> _students = [];

    public AttendanceServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Physics 11" };
        _group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _db.Context.AddRange(subject, course, _group);

        for (var i = 0; i < 3; i++)
        {
            var student = new Student
            {
                TenantId = _tenantId, FirstName = $"S{i}", LastName = "Test", EnrollmentDateUtc = _clock.UtcNow
            };
            _students.Add(student);
            _db.Context.Students.Add(student);
            _db.Context.GroupStudents.Add(new GroupStudent
            {
                GroupId = _group.Id, StudentId = student.Id, EnrolledAtUtc = _clock.UtcNow
            });
        }
        _db.Context.SaveChanges();

        _payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());

        var branding = new CenterBrandingService(
            _db.Repo<Tenant>(), new FakeCurrentUser { TenantId = _tenantId }, new FakeFileStorage(), new FakeStreamTokenService(), TestImageUrls.Create(), _db.UnitOfWork);
        _qrService = new StudentQrCodeService(
            _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.Repo<Group>(), _db.UnitOfWork,
            new QrCoderImageGenerator(), _payments, branding, _clock);

        var lessonWatch = new LessonWatchService(
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.Repo<LessonResourceWatch>(),
            TestEntitlements.Create(_db, _clock), _db.Repo<Student>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock);

        _service = new AttendanceService(
            _db.Repo<AttendanceSession>(), _db.Repo<AttendanceRecord>(),
            _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.UnitOfWork,
            _qrService, _notifications, _payments, lessonWatch,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new TeacherOS.Application.Notifications.WhatsAppContactsBuilder(
                _db.Repo<TeacherOS.Domain.Students.Student>(),
                _db.Repo<TeacherOS.Domain.Parents.StudentParent>(),
                _db.Repo<TeacherOS.Domain.Parents.Parent>(),
                _db.Repo<TeacherOS.Domain.Tenancy.Tenant>(),
                Microsoft.Extensions.Options.Options.Create(new TeacherOS.Application.Common.AppOptions())),
            new CreateAttendanceSessionRequestValidator(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<TeacherOS.Domain.Students.Student>(), TestEntitlements.Create(_db, _clock));
    }

    private Task<AttendanceSessionDto> NewSession() =>
        _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_group.Id, null, null, null));

    private (Lesson Lesson, List<LessonResource> Videos) NewLessonWithVideos(int videoCount = 1)
    {
        var lesson = new Lesson { TenantId = _tenantId, CourseId = _group.CourseId, Title = "L1", IsPublished = true };
        var videos = Enumerable.Range(1, videoCount)
            .Select(i => new LessonResource
            {
                TenantId = _tenantId, LessonId = lesson.Id, ResourceType = LessonResourceType.Video,
                FileName = $"part{i}.mp4", StoredPath = $"lessons/part{i}.mp4", SortOrder = i
            })
            .ToList();
        _db.Context.Add(lesson);
        _db.Context.AddRange(videos);
        _db.Context.SaveChanges();
        return (lesson, videos);
    }

    [Fact]
    public async Task Session_ExposesFullRoster_Unmarked()
    {
        var session = await NewSession();
        var detail = await _service.GetSessionAsync(session.Id);

        Assert.Equal(3, detail.Roster.Count);
        Assert.All(detail.Roster, r => Assert.Null(r.Status));
    }

    [Fact]
    public async Task MarkRecords_BulkUpsert_OverwritesExisting()
    {
        var session = await NewSession();

        await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null),
            new MarkRecordItem(_students[1].Id, AttendanceStatus.Absent, "sick")
        ]));

        // Overwrite: student 1 arrived late after being marked absent.
        var detail = await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[1].Id, AttendanceStatus.Late, null)
        ]));

        var marks = detail.Roster.ToDictionary(r => r.StudentId, r => r.Status);
        Assert.Equal(AttendanceStatus.Present, marks[_students[0].Id]);
        Assert.Equal(AttendanceStatus.Late, marks[_students[1].Id]);
        Assert.Null(marks[_students[2].Id]);
    }

    [Fact]
    public async Task MarkRecords_ForStudentNotInGroup_Fails()
    {
        var outsider = new Student
        {
            TenantId = _tenantId, FirstName = "Out", LastName = "Sider", EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.Students.Add(outsider);
        _db.Context.SaveChanges();

        var session = await NewSession();
        await Assert.ThrowsAsync<NotFoundException>(() => _service.MarkRecordsAsync(
            session.Id, new MarkRecordsRequest([new MarkRecordItem(outsider.Id, AttendanceStatus.Present, null)])));
    }

    [Fact]
    public async Task QrCheckin_MarksPresent_WithQrMethod()
    {
        var session = await NewSession();
        var qr = await _qrService.GetOrCreateCurrentAsync(_students[0].Id);

        var result = await _service.QrCheckinAsync(session.Id, qr.Token);

        Assert.True(result.IsValid);
        Assert.True(result.Marked);
        Assert.Equal(_students[0].Id, result.StudentId);

        var detail = await _service.GetSessionAsync(session.Id);
        var entry = detail.Roster.Single(r => r.StudentId == _students[0].Id);
        Assert.Equal(AttendanceStatus.Present, entry.Status);
        Assert.Equal(CheckinMethod.Qr, entry.Method);
    }

    [Fact]
    public async Task ExternalCodeCheckin_MarksPresent_WithExternalCodeMethod()
    {
        var student = _students[0];
        student.ExternalCode = "STU-1042";
        _db.Context.SaveChanges();
        var session = await NewSession();

        var result = await _service.ExternalCodeCheckinAsync(session.Id, "  STU-1042  ");

        Assert.True(result.IsValid);
        Assert.True(result.Marked);
        Assert.Equal(student.Id, result.StudentId);

        var entry = (await _service.GetSessionAsync(session.Id)).Roster
            .Single(r => r.StudentId == student.Id);
        Assert.Equal(AttendanceStatus.Present, entry.Status);
        Assert.Equal(CheckinMethod.ExternalCode, entry.Method);
    }

    [Fact]
    public async Task ExternalCodeCheckin_UnknownOrDuplicateCode_WritesNothing()
    {
        var session = await NewSession();

        var unknown = await _service.ExternalCodeCheckinAsync(session.Id, "MISSING");
        Assert.False(unknown.IsValid);

        _students[0].ExternalCode = "DUPLICATE";
        _students[1].ExternalCode = "DUPLICATE";
        _db.Context.SaveChanges();

        var duplicate = await _service.ExternalCodeCheckinAsync(session.Id, "DUPLICATE");
        Assert.False(duplicate.IsValid);
        Assert.Contains("more than one student", duplicate.Reason);
        Assert.Empty(_db.Context.AttendanceRecords);
    }

    [Fact]
    public async Task QrCheckin_StudentNotEnrolled_IsRejected()
    {
        var outsider = new Student
        {
            TenantId = _tenantId, FirstName = "Out", LastName = "Sider", EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.Students.Add(outsider);
        _db.Context.SaveChanges();
        var qr = await _qrService.GetOrCreateCurrentAsync(outsider.Id);

        var session = await NewSession();
        var result = await _service.QrCheckinAsync(session.Id, qr.Token);

        Assert.False(result.IsValid);
        Assert.Contains("not enrolled", result.Reason);
    }

    [Fact]
    public async Task StudentSummary_ComputesRate()
    {
        var s1 = await NewSession();
        var s2 = await NewSession();
        var s3 = await NewSession();
        var studentId = _students[0].Id;

        await _service.MarkRecordsAsync(s1.Id, new MarkRecordsRequest([new MarkRecordItem(studentId, AttendanceStatus.Present, null)]));
        await _service.MarkRecordsAsync(s2.Id, new MarkRecordsRequest([new MarkRecordItem(studentId, AttendanceStatus.Late, null)]));
        await _service.MarkRecordsAsync(s3.Id, new MarkRecordsRequest([new MarkRecordItem(studentId, AttendanceStatus.Absent, null)]));

        var summary = await _service.GetStudentSummaryAsync(studentId);

        Assert.Equal(3, summary.TotalSessions);
        Assert.Equal(1, summary.Present);
        Assert.Equal(1, summary.Late);
        Assert.Equal(1, summary.Absent);
        Assert.Equal(66.7, summary.AttendanceRate); // (present + late) / total
    }

    [Fact]
    public async Task MarkRecords_PresentOrLateInLessonSession_CreditsLessonVideosAsWatched()
    {
        var (lesson, videos) = NewLessonWithVideos(videoCount: 2);
        var session = await _service.CreateSessionAsync(
            new CreateAttendanceSessionRequest(_group.Id, null, null, lesson.Id));

        await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null),
            new MarkRecordItem(_students[1].Id, AttendanceStatus.Late, null),
            new MarkRecordItem(_students[2].Id, AttendanceStatus.Absent, null)
        ]));

        // Present and Late both sat the lesson: every video is credited for them.
        foreach (var video in videos)
        {
            var watched = _db.Context.LessonResourceWatches
                .Where(w => w.LessonResourceId == video.Id && w.CompletedAtUtc != null)
                .Select(w => w.StudentId)
                .ToHashSet();
            Assert.Equal(new HashSet<Guid> { _students[0].Id, _students[1].Id }, watched);
        }
    }

    [Fact]
    public async Task MarkRecords_ResavingTheSheet_KeepsTheOriginalCompletionMoment()
    {
        var (lesson, _) = NewLessonWithVideos();
        var session = await _service.CreateSessionAsync(
            new CreateAttendanceSessionRequest(_group.Id, null, null, lesson.Id));
        var mark = new MarkRecordsRequest([new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null)]);

        await _service.MarkRecordsAsync(session.Id, mark);
        var completedAt = _db.Context.LessonResourceWatches.Single().CompletedAtUtc;
        Assert.Equal(_clock.UtcNow, completedAt);

        _clock.UtcNow = _clock.UtcNow.AddHours(1);
        await _service.MarkRecordsAsync(session.Id, mark);
        Assert.Equal(completedAt, _db.Context.LessonResourceWatches.Single().CompletedAtUtc);
    }

    [Fact]
    public async Task MarkRecords_SessionWithoutLesson_TracksNoWatches()
    {
        NewLessonWithVideos();
        var session = await NewSession();

        await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null)
        ]));

        Assert.Empty(_db.Context.LessonResourceWatches);
    }

    [Fact]
    public async Task OnlineAttendance_OpensTheGroupsSheet_MarkedOnline_AndCreditsTheVideos()
    {
        var (lesson, videos) = NewLessonWithVideos();
        var liveStart = _clock.UtcNow.AddHours(-1);

        var marked = await _service.RecordOnlineAttendanceAsync(lesson, liveStart, [_students[0].Id]);

        Assert.Equal(new[] { _students[0].Id }, marked);
        var sheet = _db.Context.AttendanceSessions.Single();
        Assert.Equal((_group.Id, (Guid?)lesson.Id, liveStart), (sheet.GroupId, sheet.LessonId, sheet.SessionDateUtc));
        // Opened by the broadcast, so born ended: it must never mark the rest of the group absent.
        Assert.NotNull(sheet.EndedAtUtc);
        var record = _db.Context.AttendanceRecords.Single();
        Assert.Equal((_students[0].Id, AttendanceStatus.Present, CheckinMethod.Online), (record.StudentId, record.Status, record.Method));
        var watch = _db.Context.LessonResourceWatches.Single();
        Assert.Equal((_students[0].Id, videos[0].Id), (watch.StudentId, watch.LessonResourceId));
        Assert.NotNull(watch.CompletedAtUtc);
    }

    [Fact]
    public async Task OnlineAttendance_JoinsTheSameDaysSheet_AndKeepsMarksThatAlreadyCount()
    {
        // The class was held in the room and broadcast at once: one sheet for both.
        var (lesson, _) = NewLessonWithVideos();
        var session = await _service.CreateSessionAsync(
            new CreateAttendanceSessionRequest(_group.Id, null, null, lesson.Id));
        await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Late, "traffic"),
            new MarkRecordItem(_students[1].Id, AttendanceStatus.Absent, null)
        ]));

        var marked = await _service.RecordOnlineAttendanceAsync(
            lesson, _clock.UtcNow.AddMinutes(5), [_students[0].Id, _students[1].Id, _students[2].Id]);

        Assert.Single(_db.Context.AttendanceSessions);
        Assert.Equal(new[] { _students[1].Id, _students[2].Id }.Order(), marked.Order());
        var records = _db.Context.AttendanceRecords.ToDictionary(r => r.StudentId);
        // Came to the room late: that mark stands, it is not rewritten as "online".
        Assert.Equal((AttendanceStatus.Late, CheckinMethod.Manual), (records[_students[0].Id].Status, records[_students[0].Id].Method));
        // Marked absent from the room but followed the broadcast: present, online.
        Assert.Equal((AttendanceStatus.Present, CheckinMethod.Online), (records[_students[1].Id].Status, records[_students[1].Id].Method));
        Assert.Equal((AttendanceStatus.Present, CheckinMethod.Online), (records[_students[2].Id].Status, records[_students[2].Id].Method));
    }

    [Fact]
    public async Task OnlineAttendance_IgnoresAStudentOutsideTheLessonsAudience()
    {
        var (lesson, _) = NewLessonWithVideos();
        var outsider = new Student { TenantId = _tenantId, FirstName = "Out", LastName = "Sider", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Students.Add(outsider);
        _db.Context.SaveChanges();

        var marked = await _service.RecordOnlineAttendanceAsync(lesson, _clock.UtcNow, [outsider.Id]);

        Assert.Empty(marked);
        Assert.Empty(_db.Context.AttendanceRecords);
    }

    [Fact]
    public async Task QrCheckin_LessonSession_CreditsLessonVideosAsWatched()
    {
        var (lesson, videos) = NewLessonWithVideos();
        var session = await _service.CreateSessionAsync(
            new CreateAttendanceSessionRequest(_group.Id, null, null, lesson.Id));
        var qr = await _qrService.GetOrCreateCurrentAsync(_students[0].Id);

        var result = await _service.QrCheckinAsync(session.Id, qr.Token);

        Assert.True(result.Marked);
        var watch = _db.Context.LessonResourceWatches.Single();
        Assert.Equal(videos[0].Id, watch.LessonResourceId);
        Assert.Equal(_students[0].Id, watch.StudentId);
        Assert.NotNull(watch.CompletedAtUtc);
    }

    [Fact]
    public async Task QrCheckin_PaymentOverdueScan_WritesNoAttendanceRecord()
    {
        var session = await NewSession();
        var student = _students[0];
        var pass = await _qrService.GetOrCreateCurrentAsync(student.Id);

        // Monthly plan started long ago, never paid → the scan must be refused.
        var plan = new TeacherOS.Domain.Payments.PaymentPlan
        {
            TenantId = _tenantId, Name = "Monthly", Amount = 300,
            BillingCycle = TeacherOS.Domain.Payments.BillingCycle.Monthly
        };
        _db.Context.Add(plan);
        _db.Context.Add(new TeacherOS.Domain.Payments.StudentSubscription
        {
            TenantId = _tenantId, StudentId = student.Id, PaymentPlanId = plan.Id,
            StartDateUtc = _clock.UtcNow.AddMonths(-3)
        });
        _db.Context.SaveChanges();

        var result = await _service.QrCheckinAsync(session.Id, pass.Token);

        Assert.False(result.IsValid);
        Assert.Contains("Payment overdue", result.Reason);
        Assert.Equal(0, _db.Context.AttendanceRecords.Count()); // nothing was marked
    }

    [Fact]
    public async Task QrCheckin_PerSessionPlan_RefusedUntilAttendedSessionsArePaid()
    {
        var student = _students[0];
        var plan = new TeacherOS.Domain.Payments.PaymentPlan
        {
            TenantId = _tenantId, Name = "Per session", Amount = 100,
            BillingCycle = TeacherOS.Domain.Payments.BillingCycle.PerSession
        };
        _db.Context.Add(plan);
        _db.Context.Add(new TeacherOS.Domain.Payments.StudentSubscription
        {
            TenantId = _tenantId, StudentId = student.Id, PaymentPlanId = plan.Id,
            StartDateUtc = _clock.UtcNow.AddDays(-7)
        });
        _db.Context.SaveChanges();

        var pass = await _qrService.GetOrCreateCurrentAsync(student.Id);

        // Per-session = prepay: the session being scanned must already be paid for, so
        // even the first scan is refused with nothing owed-yet-paid, and nothing is marked.
        var unpaid = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.False(unpaid.IsValid);
        Assert.False(unpaid.Marked);
        Assert.Equal(0, _db.Context.AttendanceRecords.Count());

        // Pay for one session → the scan into a session goes through and is marked.
        Pay(student.Id, 100);
        var firstPaid = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.True(firstPaid.IsValid);
        Assert.True(firstPaid.Marked);
        Assert.Equal(1, _db.Context.AttendanceRecords.Count());

        // The credit is now consumed; the NEXT session's scan is refused up front —
        // not one session later — and marks nothing.
        var second = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.False(second.IsValid);
        Assert.False(second.Marked);
        Assert.Equal(1, _db.Context.AttendanceRecords.Count());

        // Settling the next session's fee at the door reopens the very same pass.
        Pay(student.Id, 100);
        var settled = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.True(settled.IsValid);
        Assert.True(settled.Marked);
        Assert.Equal(2, _db.Context.AttendanceRecords.Count());
    }

    private void Pay(Guid studentId, decimal amount)
    {
        _db.Context.Add(new TeacherOS.Domain.Payments.PaymentTransaction
        {
            TenantId = _tenantId, StudentId = studentId, Amount = amount, PaymentDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task QrCheckin_PerSession_RescanOfPaidSession_ChargesNoExtraCredit()
    {
        var student = _students[0];
        var plan = new TeacherOS.Domain.Payments.PaymentPlan
        {
            TenantId = _tenantId, Name = "Per session", Amount = 100,
            BillingCycle = TeacherOS.Domain.Payments.BillingCycle.PerSession
        };
        _db.Context.Add(plan);
        _db.Context.Add(new TeacherOS.Domain.Payments.StudentSubscription
        {
            TenantId = _tenantId, StudentId = student.Id, PaymentPlanId = plan.Id,
            StartDateUtc = _clock.UtcNow.AddDays(-7)
        });
        _db.Context.SaveChanges();
        Pay(student.Id, 100);

        var pass = await _qrService.GetOrCreateCurrentAsync(student.Id);
        var session = await NewSession();

        // First scan of the paid session marks the student present.
        var first = await _service.QrCheckinAsync(session.Id, pass.Token);
        Assert.True(first.IsValid);
        Assert.True(first.Marked);

        // Re-scanning the SAME session must not demand another paid credit — the session
        // is already recorded, so idempotent re-scans stay valid and add no record.
        var rescan = await _service.QrCheckinAsync(session.Id, pass.Token);
        Assert.True(rescan.IsValid);
        Assert.True(rescan.Marked);
        Assert.Equal(1, _db.Context.AttendanceRecords.Count());
    }

    [Fact]
    public async Task QrCheckin_MonthlyPlanCurrent_IsUnaffectedByPerSessionGate()
    {
        // A non-per-session student current on fees scans in normally.
        var student = _students[1];
        var plan = new TeacherOS.Domain.Payments.PaymentPlan
        {
            TenantId = _tenantId, Name = "Monthly", Amount = 300,
            BillingCycle = TeacherOS.Domain.Payments.BillingCycle.Monthly
        };
        _db.Context.Add(plan);
        _db.Context.Add(new TeacherOS.Domain.Payments.StudentSubscription
        {
            TenantId = _tenantId, StudentId = student.Id, PaymentPlanId = plan.Id,
            StartDateUtc = _clock.UtcNow.AddDays(-3)
        });
        _db.Context.SaveChanges();
        Pay(student.Id, 300);

        var pass = await _qrService.GetOrCreateCurrentAsync(student.Id);
        var result = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.True(result.IsValid);
        Assert.True(result.Marked);
    }

    [Fact]
    public async Task Save_LeavesUnmarkedStudentsUnmarked_UntilTheLessonEnds()
    {
        var session = await NewSession();

        var saved = await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null)
        ]));

        // Saving mid-lesson: the two who are not here yet are late at worst, not absent.
        Assert.Null(saved.Session.EndedAtUtc);
        Assert.Equal(2, saved.Roster.Count(r => r.Status is null));
        Assert.Empty(_notifications.AbsenceAlerts);
    }

    [Fact]
    public async Task EndSession_MarksUnmarkedAbsent_AndAlertsParentsOnce()
    {
        var session = await NewSession();
        await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null)
        ]));

        var ended = await _service.EndSessionAsync(session.Id);

        var marks = ended.Roster.ToDictionary(r => r.StudentId, r => r.Status);
        Assert.Equal(_clock.UtcNow, ended.Session.EndedAtUtc);
        Assert.Equal(AttendanceStatus.Present, marks[_students[0].Id]);
        Assert.Equal(AttendanceStatus.Absent, marks[_students[1].Id]);
        Assert.Equal(AttendanceStatus.Absent, marks[_students[2].Id]);
        Assert.Equal(
            new[] { _students[1].Id, _students[2].Id }.OrderBy(id => id),
            _notifications.AbsenceAlerts.Select(a => a.StudentId).OrderBy(id => id));

        // Ending again (the auto-end sweep after the teacher, a double click) changes nothing.
        await _service.EndSessionAsync(session.Id);
        Assert.Equal(2, _notifications.AbsenceAlerts.Count);
        Assert.Equal(3, _db.Context.AttendanceRecords.Count());
    }

    [Fact]
    public async Task EndSession_SavesTheFinalMarksFirst_SoALateArrivalIsNotAbsent()
    {
        var session = await NewSession();

        var ended = await _service.EndSessionAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null),
            new MarkRecordItem(_students[1].Id, AttendanceStatus.Late, null)
        ]));

        var marks = ended.Roster.ToDictionary(r => r.StudentId, r => r.Status);
        Assert.Equal(AttendanceStatus.Late, marks[_students[1].Id]);
        Assert.Equal(AttendanceStatus.Absent, marks[_students[2].Id]);
        Assert.Equal(_students[2].Id, Assert.Single(_notifications.AbsenceAlerts).StudentId);
    }

    [Fact]
    public async Task EndSession_MarkCanStillBeCorrectedAfterwards()
    {
        var session = await NewSession();
        await _service.EndSessionAsync(session.Id);

        var corrected = await _service.MarkRecordsAsync(session.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Late, null)
        ]));

        Assert.Equal(AttendanceStatus.Late, corrected.Roster.Single(r => r.StudentId == _students[0].Id).Status);
        Assert.NotNull(corrected.Session.EndedAtUtc);
    }

    [Fact]
    public async Task EndSession_SkipsStudentsWhoAttendedAnotherSittingOfTheLesson()
    {
        var (lesson, _) = NewLessonWithVideos();
        var first = await _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_group.Id, null, "Part 1", lesson.Id));
        var second = await _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_group.Id, null, "Part 2", lesson.Id));
        await _service.MarkRecordsAsync(first.Id, new MarkRecordsRequest([
            new MarkRecordItem(_students[0].Id, AttendanceStatus.Present, null)
        ]));

        var ended = await _service.EndSessionAsync(second.Id);

        // Student 0 sat the lesson in the other sitting: not absent from the lesson.
        var marks = ended.Roster.ToDictionary(r => r.StudentId, r => r.Status);
        Assert.Null(marks[_students[0].Id]);
        Assert.Equal(AttendanceStatus.Absent, marks[_students[1].Id]);
        Assert.DoesNotContain(_notifications.AbsenceAlerts, a => a.StudentId == _students[0].Id);
    }

    public void Dispose() => _db.Dispose();
}
