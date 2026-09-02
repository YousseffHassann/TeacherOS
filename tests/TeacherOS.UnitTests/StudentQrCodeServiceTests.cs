using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

public class StudentQrCodeServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly StudentQrCodeService _service;
    private readonly Student _student;
    private readonly Guid _tenantId;
    private readonly PaymentService _payments;

    public StudentQrCodeServiceTests()
    {
        var tenantId = Guid.NewGuid();
        _tenantId = tenantId;
        _db = new TestDb(new FakeTenantProvider { TenantId = tenantId });
        _student = new Student
        {
            TenantId = tenantId,
            FirstName = "Ali",
            LastName = "Ahmed",
            GradeLevel = "Grade 11",
            EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.Students.Add(_student);
        _db.Context.SaveChanges();

        _payments = new PaymentService(
                _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
                _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
                new FakeCurrentUser { TenantId = _tenantId }, _clock,
                new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
        _service = new StudentQrCodeService(
            _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.UnitOfWork,
            new QrCoderImageGenerator(), _payments, _clock);
    }

    [Fact]
    public async Task FirstRequest_CreatesCodeBoundToCurrentMonth()
    {
        var dto = await _service.GetOrCreateCurrentAsync(_student.Id);

        Assert.Equal(2026, dto.PeriodYear);
        Assert.Equal(7, dto.PeriodMonth);
        Assert.Equal(new DateTime(2026, 7, 1), dto.ValidFromUtc);
        Assert.Equal(new DateTime(2026, 8, 1), dto.ValidToUtc);
        Assert.NotEmpty(dto.PngBase64);
    }

    [Fact]
    public async Task SameMonth_ReturnsSameToken()
    {
        var first = await _service.GetOrCreateCurrentAsync(_student.Id);
        _clock.UtcNow = _clock.UtcNow.AddDays(20); // still July
        var second = await _service.GetOrCreateCurrentAsync(_student.Id);

        Assert.Equal(first.Token, second.Token);
    }

    [Fact]
    public async Task MonthRollover_IssuesNewToken_AndOldTokenStopsValidating()
    {
        var july = await _service.GetOrCreateCurrentAsync(_student.Id);

        _clock.UtcNow = new DateTime(2026, 8, 2, 9, 0, 0, DateTimeKind.Utc);
        var august = await _service.GetOrCreateCurrentAsync(_student.Id);

        Assert.NotEqual(july.Token, august.Token);

        var oldScan = await _service.ValidateTokenAsync(july.Token);
        Assert.False(oldScan.IsValid);
        Assert.Contains("expired", oldScan.Reason, StringComparison.OrdinalIgnoreCase);

        var newScan = await _service.ValidateTokenAsync(august.Token);
        Assert.True(newScan.IsValid);
        Assert.Equal(_student.Id, newScan.StudentId);
    }

    [Fact]
    public async Task ValidateToken_AcceptsFullScannedPayloadWithPrefix()
    {
        var dto = await _service.GetOrCreateCurrentAsync(_student.Id);

        var result = await _service.ValidateTokenAsync(StudentQrCodeService.PayloadPrefix + dto.Token);

        Assert.True(result.IsValid);
        Assert.Equal("Ali Ahmed", result.StudentName);
    }

    [Fact]
    public async Task Regenerate_RevokesOldToken()
    {
        var original = await _service.GetOrCreateCurrentAsync(_student.Id);
        var replacement = await _service.RegenerateAsync(_student.Id);

        Assert.NotEqual(original.Token, replacement.Token);

        var oldScan = await _service.ValidateTokenAsync(original.Token);
        Assert.False(oldScan.IsValid);
        Assert.Contains("revoked", oldScan.Reason, StringComparison.OrdinalIgnoreCase);

        var newScan = await _service.ValidateTokenAsync(replacement.Token);
        Assert.True(newScan.IsValid);
    }

    [Fact]
    public async Task UnknownToken_IsRejected()
    {
        var result = await _service.ValidateTokenAsync("definitely-not-issued");
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Scan_BlockedWhenPaymentLapsed_WorksAgainAfterPaying()
    {
        // Subscribed to a monthly plan two months ago, never paid → suspended.
        Subscribe(BillingCycle.Monthly, startMonthsAgo: 2);

        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.False(pass.PaymentCurrent);

        var blocked = await _service.ValidateTokenAsync(pass.Token);
        Assert.False(blocked.IsValid);
        Assert.Contains("Payment overdue", blocked.Reason);
        Assert.Equal(_student.Id, blocked.StudentId); // door staff still sees who it is

        // Recording a payment reactivates the very same pass — nothing to reissue.
        await _payments.RecordAsync(new RecordPaymentRequest(_student.Id, null, 300, "Cash", null, null));

        var restored = await _service.ValidateTokenAsync(pass.Token);
        Assert.True(restored.IsValid);
        Assert.True((await _service.GetOrCreateCurrentAsync(_student.Id)).PaymentCurrent);
    }

    [Fact]
    public async Task Scan_StudentWithoutPaymentFootprint_IsNotGated()
    {
        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.True(pass.PaymentCurrent);
        Assert.True((await _service.ValidateTokenAsync(pass.Token)).IsValid);
    }

    private void Subscribe(BillingCycle cycle, int startMonthsAgo)
    {
        var plan = new PaymentPlan
        {
            TenantId = _student.TenantId, Name = $"{cycle} plan", Amount = 300, BillingCycle = cycle
        };
        _db.Context.Add(plan);
        _db.Context.Add(new StudentSubscription
        {
            TenantId = _student.TenantId,
            StudentId = _student.Id,
            PaymentPlanId = plan.Id,
            StartDateUtc = _clock.UtcNow.AddMonths(-startMonthsAgo)
        });
        _db.Context.SaveChanges();
    }

    private void Pay(int monthsAgo)
    {
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _student.TenantId,
            StudentId = _student.Id,
            Amount = 300,
            PaymentDateUtc = _clock.UtcNow.AddMonths(-monthsAgo)
        });
        _db.Context.SaveChanges();
    }

    private void Attend(int daysAgo)
    {
        var session = new AttendanceSession
        {
            TenantId = _student.TenantId,
            GroupId = Guid.NewGuid(),
            SessionDateUtc = _clock.UtcNow.AddDays(-daysAgo)
        };
        _db.Context.Add(session);
        _db.Context.Add(new AttendanceRecord
        {
            AttendanceSessionId = session.Id,
            StudentId = _student.Id,
            Status = AttendanceStatus.Present,
            RecordedAtUtc = session.SessionDateUtc
        });
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task Scan_PerSessionPlan_BlockedWhileAttendedSessionsUnpaid()
    {
        Subscribe(BillingCycle.PerSession, startMonthsAgo: 1); // 300 per session
        Attend(daysAgo: 8);
        Attend(daysAgo: 1);
        Pay(monthsAgo: 0); // recent, but covers only one of the two sessions

        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.False(pass.PaymentCurrent);

        var blocked = await _service.ValidateTokenAsync(pass.Token);
        Assert.False(blocked.IsValid);
        Assert.Contains("Payment overdue", blocked.Reason);

        Pay(monthsAgo: 0); // settling the second session at the door reopens the pass
        Assert.True((await _service.ValidateTokenAsync(pass.Token)).IsValid);
    }

    [Fact]
    public async Task OneTimePlan_SinglePaymentSettlesThePassForever()
    {
        Subscribe(BillingCycle.OneTime, startMonthsAgo: 8);
        Pay(monthsAgo: 7); // paid once, long ago

        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.True(pass.PaymentCurrent);
        Assert.True((await _service.ValidateTokenAsync(pass.Token)).IsValid);
    }

    [Fact]
    public async Task QuarterlyPlan_UsesAThreeMonthWindow()
    {
        Subscribe(BillingCycle.Quarterly, startMonthsAgo: 8);
        Pay(monthsAgo: 2); // inside the quarter → fine

        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.True((await _service.ValidateTokenAsync(pass.Token)).IsValid);

        Pay(monthsAgo: 2); // most recent stays 2 months old
        _clock.UtcNow = _clock.UtcNow.AddMonths(2); // now 4 months since last payment
        // Token itself is month-bound, so ask for the fresh month's pass first.
        var latest = await _service.GetOrCreateCurrentAsync(_student.Id);
        Assert.False(latest.PaymentCurrent);
        var scan = await _service.ValidateTokenAsync(latest.Token);
        Assert.False(scan.IsValid);
    }

    [Fact]
    public async Task OnlineOnlyStudent_GetsNoPass_AndNoRowIsMinted()
    {
        _student.IsOnlineOnly = true;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.GetOrCreateCurrentAsync(_student.Id));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => _service.RegenerateAsync(_student.Id));
        Assert.Empty(_db.Context.StudentQrCodes);
    }

    [Fact]
    public async Task OnlineOnlyStudent_LeftoverTokenFromBeforeTheSwitch_StopsValidating()
    {
        var pass = await _service.GetOrCreateCurrentAsync(_student.Id);
        _student.IsOnlineOnly = true;
        _db.Context.SaveChanges();

        var scan = await _service.ValidateTokenAsync(pass.Token);
        Assert.False(scan.IsValid);
        Assert.Contains("Online-only", scan.Reason);
    }

    public void Dispose() => _db.Dispose();
}
