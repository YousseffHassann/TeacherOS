using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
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
                _db.Repo<Student>(), _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId }, _clock,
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
        // Subscribed two months ago, never paid → the pass is suspended.
        _db.Context.Add(new StudentSubscription
        {
            TenantId = _student.TenantId,
            StudentId = _student.Id,
            PaymentPlanId = Guid.NewGuid(),
            StartDateUtc = _clock.UtcNow.AddMonths(-2)
        });
        _db.Context.SaveChanges();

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

    public void Dispose() => _db.Dispose();
}
