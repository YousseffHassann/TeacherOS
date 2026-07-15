using TeacherOS.Application.Attendance;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Students;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

public class AttendanceServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly AttendanceService _service;
    private readonly StudentQrCodeService _qrService;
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

        _qrService = new StudentQrCodeService(
            _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.UnitOfWork,
            new QrCoderImageGenerator(), new PaymentService(
                _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
                _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
                new FakeCurrentUser { TenantId = _tenantId }, _clock,
                new CreatePlanRequestValidator(), new RecordPaymentRequestValidator()), _clock);

        _service = new AttendanceService(
            _db.Repo<AttendanceSession>(), _db.Repo<AttendanceRecord>(),
            _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.UnitOfWork,
            _qrService, new FakeNotificationService(),
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new TeacherOS.Application.Notifications.WhatsAppContactsBuilder(
                _db.Repo<TeacherOS.Domain.Students.Student>(),
                _db.Repo<TeacherOS.Domain.Parents.StudentParent>(),
                _db.Repo<TeacherOS.Domain.Parents.Parent>(),
                Microsoft.Extensions.Options.Options.Create(new TeacherOS.Application.Common.AppOptions())),
            new CreateAttendanceSessionRequestValidator());
    }

    private Task<AttendanceSessionDto> NewSession() =>
        _service.CreateSessionAsync(new CreateAttendanceSessionRequest(_group.Id, null, null, null));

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

        // Nothing attended yet, so nothing is owed: the first scan goes through.
        var first = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.True(first.IsValid);

        // That session was never paid for → the next scan is refused, nothing marked.
        var second = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.False(second.IsValid);
        Assert.False(second.Marked);
        Assert.Contains("Payment overdue", second.Reason);
        Assert.Equal(1, _db.Context.AttendanceRecords.Count());

        // Settling the session fee at the door reopens the very same pass.
        _db.Context.Add(new TeacherOS.Domain.Payments.PaymentTransaction
        {
            TenantId = _tenantId, StudentId = student.Id, Amount = 100, PaymentDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        var settled = await _service.QrCheckinAsync((await NewSession()).Id, pass.Token);
        Assert.True(settled.IsValid);
        Assert.True(settled.Marked);
    }

    [Fact]
    public async Task TempRepro_PerSession_SameSessionRescan()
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

        // Fully settled (owes 0, paid 0). First scan of session N passes.
        var session = await NewSession();
        var first = await _service.QrCheckinAsync(session.Id, pass.Token);
        Assert.True(first.IsValid);

        // Immediate re-scan of the SAME session.
        var second = await _service.QrCheckinAsync(session.Id, pass.Token);
        Console.WriteLine($"REPRO double-scan: IsValid={second.IsValid} Marked={second.Marked} Reason={second.Reason}");

        // Variant: settled student (paid for session N), marked Late by teacher in
        // session N+1, then scans to correct Late -> Present.
        _db.Context.Add(new TeacherOS.Domain.Payments.PaymentTransaction
        {
            TenantId = _tenantId, StudentId = student.Id, Amount = 100, PaymentDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        var next = await NewSession();
        await _service.MarkRecordsAsync(next.Id, new MarkRecordsRequest([
            new MarkRecordItem(student.Id, AttendanceStatus.Late, null)
        ]));
        var corrective = await _service.QrCheckinAsync(next.Id, pass.Token);
        Console.WriteLine($"REPRO late-correct: IsValid={corrective.IsValid} Marked={corrective.Marked} Reason={corrective.Reason}");
        var status = _db.Context.AttendanceRecords.Single(r => r.AttendanceSessionId == next.Id).Status;
        Console.WriteLine($"REPRO late-correct record status stays: {status}");
    }

    public void Dispose() => _db.Dispose();
}
