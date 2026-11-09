using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// Attendance for a lesson taught in several sittings or sold as a course of its own: the
/// lesson's own sheets seat its group members and its enrollees, group sheets of the lesson
/// seat its enrollees too, and every check-in method (manual, QR, code, live) works for both.
/// </summary>
public class LessonAttendanceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Group _groupA;
    private readonly Group _groupB;
    private readonly Student _ali;    // group A — the lesson's group
    private readonly Student _mona;   // group B — not the lesson's group
    private readonly Student _omar;   // no group at all
    private readonly Lesson _lesson;
    private readonly PaymentService _payments;
    private readonly StudentQrCodeService _qr;
    private readonly AttendanceService _service;

    public LessonAttendanceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Mechanics" };
        _groupA = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Saturday" };
        _groupB = new Group { TenantId = _tenantId, CourseId = Guid.NewGuid(), Name = "Chemistry" };
        _ali = NewStudent("Ali");
        _mona = NewStudent("Mona");
        _omar = NewStudent("Omar");
        _lesson = new Lesson
        {
            TenantId = _tenantId, CourseId = course.Id, GroupId = _groupA.Id, Title = "Newton's laws",
            IsPublished = true, AccessMode = LessonAccessMode.GroupsOrPurchase, Price = 80m
        };
        _db.Context.AddRange(subject, course, _groupA, _groupB, _ali, _mona, _omar, _lesson);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = _groupA.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _groupB.Id, StudentId = _mona.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
        _qr = new StudentQrCodeService(
            _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.Repo<Group>(), _db.UnitOfWork,
            new QrCoderImageGenerator(), _payments,
            new CenterBrandingService(_db.Repo<Tenant>(), new FakeCurrentUser { TenantId = _tenantId },
                new FakeFileStorage(), new FakeStreamTokenService(), TestImageUrls.Create(), _db.UnitOfWork),
            _clock);
        var entitlements = TestEntitlements.Create(_db, _clock, _payments);
        var user = new FakeCurrentUser { TenantId = _tenantId };
        var watch = new LessonWatchService(
            _db.Repo<Lesson>(), _db.Repo<LessonResource>(), _db.Repo<LessonResourceWatch>(),
            entitlements, _db.Repo<Student>(), _db.UnitOfWork, user, _clock);
        _service = new AttendanceService(
            _db.Repo<AttendanceSession>(), _db.Repo<AttendanceRecord>(),
            _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.UnitOfWork,
            _qr, new FakeNotificationService(), _payments, watch, user, _clock,
            new TeacherOS.Application.Notifications.WhatsAppContactsBuilder(
                _db.Repo<Student>(), _db.Repo<TeacherOS.Domain.Parents.StudentParent>(),
                _db.Repo<TeacherOS.Domain.Parents.Parent>(), _db.Repo<Tenant>(),
                Microsoft.Extensions.Options.Options.Create(new AppOptions())),
            new CreateAttendanceSessionRequestValidator(),
            _db.Repo<Lesson>(), _db.Repo<Student>(), entitlements);
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string name) => new()
    {
        TenantId = _tenantId, FirstName = name, LastName = "Test", EnrollmentDateUtc = _clock.UtcNow
    };

    private void Enroll(Student student)
    {
        var enrollment = new LessonEnrollment { TenantId = _tenantId, LessonId = _lesson.Id, StudentId = student.Id };
        enrollment.Grant(LessonEnrollmentSource.Staff, null, _clock.UtcNow);
        _db.Context.LessonEnrollments.Add(enrollment);
        _db.Context.SaveChanges();
    }

    private Task<AttendanceSessionDto> LessonSheet() =>
        _service.CreateSessionAsync(new CreateAttendanceSessionRequest(null, null, "Part 1", _lesson.Id));

    private AttendanceRecord RecordOf(Guid sessionId, Student student) =>
        _db.Context.AttendanceRecords.Single(r => r.AttendanceSessionId == sessionId && r.StudentId == student.Id);

    [Fact]
    public async Task LessonSheet_SeatsTheLessonsGroupAndItsEnrollees()
    {
        Enroll(_omar);
        Enroll(_mona);

        var sheet = await LessonSheet();
        var detail = await _service.GetSessionAsync(sheet.Id);

        Assert.Null(detail.Session.GroupId);
        Assert.Equal("Newton's laws", detail.Session.LessonTitle);
        Assert.Equal("Mechanics", detail.Session.CourseTitle);
        var ali = Assert.Single(detail.Roster, r => r.StudentId == _ali.Id);
        Assert.Equal("Saturday", ali.GroupName);
        Assert.False(ali.EnrolledInLesson);
        // Mona's group is not the lesson's: she is here on her own enrollment, like Omar.
        Assert.All(detail.Roster.Where(r => r.StudentId != _ali.Id), r =>
        {
            Assert.Null(r.GroupName);
            Assert.True(r.EnrolledInLesson);
        });
        Assert.Equal(3, detail.Roster.Count);
    }

    [Fact]
    public async Task PurchaseOnlyLesson_SeatsEnrolleesAlone()
    {
        _lesson.AccessMode = LessonAccessMode.PurchaseOnly;
        _db.Context.SaveChanges();
        Enroll(_omar);

        var detail = await _service.GetSessionAsync((await LessonSheet()).Id);

        Assert.Equal(_omar.Id, Assert.Single(detail.Roster).StudentId);
    }

    [Fact]
    public async Task GroupSheetOfTheLesson_AlsoSeatsItsEnrollees()
    {
        Enroll(_omar);
        var sheet = await _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_groupA.Id, null, null, _lesson.Id));

        var roster = (await _service.GetSessionAsync(sheet.Id)).Roster;

        Assert.Equal(new[] { _ali.Id, _omar.Id }.OrderBy(x => x), roster.Select(r => r.StudentId).OrderBy(x => x));
        // Without the lesson, the group sheet is the group alone, as before.
        var plain = await _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_groupA.Id, null, null, null));
        Assert.Equal(_ali.Id, Assert.Single((await _service.GetSessionAsync(plain.Id)).Roster).StudentId);
    }

    [Fact]
    public async Task ManualMarks_RecordHowEachStudentAttended()
    {
        Enroll(_omar);
        var sheet = await LessonSheet();

        await _service.MarkRecordsAsync(sheet.Id, new MarkRecordsRequest([
            new MarkRecordItem(_ali.Id, AttendanceStatus.Present, null),
            new MarkRecordItem(_omar.Id, AttendanceStatus.Late, null)]));

        var ali = RecordOf(sheet.Id, _ali);
        Assert.Equal(_groupA.Id, ali.GroupId);
        Assert.False(ali.ViaLessonEnrollment);
        var omar = RecordOf(sheet.Id, _omar);
        Assert.Null(omar.GroupId);
        Assert.True(omar.ViaLessonEnrollment);

        // Mona is neither in the lesson's group nor enrolled: not on this sheet.
        await Assert.ThrowsAsync<NotFoundException>(() => _service.MarkRecordsAsync(sheet.Id,
            new MarkRecordsRequest([new MarkRecordItem(_mona.Id, AttendanceStatus.Present, null)])));
    }

    [Fact]
    public async Task QrAndExternalCode_WorkForEnrollees()
    {
        Enroll(_omar);
        Enroll(_mona);
        _omar.ExternalCode = "OM-7";
        _db.Context.SaveChanges();
        var sheet = await LessonSheet();

        var byCode = await _service.ExternalCodeCheckinAsync(sheet.Id, "OM-7");
        Assert.True(byCode.IsValid);
        Assert.Equal(CheckinMethod.ExternalCode, RecordOf(sheet.Id, _omar).Method);

        var pass = await _qr.GetOrCreateCurrentAsync(_mona.Id);
        var byQr = await _service.QrCheckinAsync(sheet.Id, pass.Token);
        Assert.True(byQr.IsValid);
        Assert.True(RecordOf(sheet.Id, _mona).ViaLessonEnrollment);
    }

    [Fact]
    public async Task QrFromSomeoneOutsideTheLesson_IsRefused()
    {
        var sheet = await LessonSheet();
        var pass = await _qr.GetOrCreateCurrentAsync(_mona.Id);

        var result = await _service.QrCheckinAsync(sheet.Id, pass.Token);

        Assert.False(result.IsValid);
        Assert.Empty(_db.Context.AttendanceRecords);
    }

    [Fact]
    public async Task EnrolleesAreNeverChargedPerSession()
    {
        // Ali pays per session and has paid for none; he also bought the lesson.
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Per session", Amount = 50m, BillingCycle = BillingCycle.PerSession };
        _db.Context.AddRange(plan, new StudentSubscription
        {
            TenantId = _tenantId, StudentId = _ali.Id, PaymentPlanId = plan.Id, GroupId = _groupA.Id,
            StartDateUtc = _clock.UtcNow.AddDays(-1)
        });
        _db.Context.SaveChanges();
        _ali.ExternalCode = "AL-1";
        _db.Context.SaveChanges();

        // Through the group, an unpaid session is refused at the door...
        var plain = await _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_groupA.Id, null, null, null));
        Assert.False((await _service.ExternalCodeCheckinAsync(plain.Id, "AL-1")).IsValid);

        // ...but the lesson he bought lets him in, and the sitting accrues nothing.
        Enroll(_ali);
        var sheet = await LessonSheet();
        Assert.True((await _service.ExternalCodeCheckinAsync(sheet.Id, "AL-1")).IsValid);
        Assert.Equal(0m, (await _payments.GetStudentStatusAsync(_ali.Id)).Balance);
    }

    [Fact]
    public async Task LiveAttendance_PutsGroupMembersOnTheirGroupSheet_AndEnrolleesOnTheLessonSheet()
    {
        Enroll(_omar);
        var lesson = _db.Context.Lessons.Where(l => l.Id == _lesson.Id).ToList().Single();
        _db.Context.Entry(lesson).Collection(l => l.Sessions).Load();

        var marked = await _service.RecordOnlineAttendanceAsync(lesson, _clock.UtcNow, [_ali.Id, _omar.Id, _mona.Id]);

        Assert.Equal(2, marked.Count); // Mona can't attend this lesson
        var sheets = _db.Context.AttendanceSessions.Where(s => s.LessonId == _lesson.Id).ToList();
        Assert.Equal(2, sheets.Count);
        var groupSheet = Assert.Single(sheets, s => s.GroupId == _groupA.Id);
        var lessonSheet = Assert.Single(sheets, s => s.GroupId == null);
        Assert.Equal(CheckinMethod.Online, RecordOf(groupSheet.Id, _ali).Method);
        Assert.True(RecordOf(lessonSheet.Id, _omar).ViaLessonEnrollment);

        // Both are the lesson's sheets; the group's list also shows the lesson sheet only when its members are on it.
        Assert.Equal(2, (await _service.GetSessionsAsync(1, 20, null, _lesson.Id)).TotalCount);
        Assert.Equal(1, (await _service.GetSessionsAsync(1, 20, _groupA.Id)).TotalCount);
    }

    [Fact]
    public async Task ASheetNeedsAGroupOrALesson()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.CreateSessionAsync(new CreateAttendanceSessionRequest(null, null, null, null)));
    }
}
