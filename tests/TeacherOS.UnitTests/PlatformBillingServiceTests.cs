using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using Xunit;

namespace TeacherOS.UnitTests;

public class PlatformBillingServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 7, 5, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeSubscriptionCache _cache = new();
    private readonly Tenant _tenant;
    private readonly PlatformBillingService _service;

    public PlatformBillingServiceTests()
    {
        _tenant = new Tenant { Name = "Nour Center", Slug = "nour-center", ApprovalStatus = TenantApprovalStatus.Approved };
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenant.Id });
        _db.Context.Tenants.Add(_tenant);
        _db.Context.SaveChanges();

        _service = new PlatformBillingService(
            _db.Repo<Tenant>(), _db.Repo<PlatformPayment>(), _db.Repo<Student>(),
            new ThrowingGateway(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenant.Id }, _clock, _cache,
            Options.Create(new PlatformBillingOptions { DefaultPricePerStudentEgp = 10, GraceDays = 7 }),
            Options.Create(new AppOptions()),
            new RecordPlatformPaymentRequestValidator(),
            new SetTenantPriceRequestValidator(),
            NullLogger<PlatformBillingService>.Instance);
    }

    /* ------------------------------------------------- state machine */

    [Fact]
    public void ComputeState_NullSubscription_IsExpired() =>
        Assert.Equal("Expired", PlatformBillingService.ComputeState(null, Now, 7).State);

    [Theory]
    [InlineData(5, "Active")]    // paid until 5 days from now
    [InlineData(-3, "Grace")]    // expired 3 days ago, inside the 7-day grace
    [InlineData(-8, "Expired")]  // expired 8 days ago, grace over
    public void ComputeState_MapsTheWindows(int daysFromNow, string expected) =>
        Assert.Equal(expected, PlatformBillingService.ComputeState(Now.AddDays(daysFromNow), Now, 7).State);

    [Fact]
    public void ComputeState_GraceBoundary_IsExactlyAtGraceEnd()
    {
        var until = Now.AddDays(-7);
        Assert.Equal("Expired", PlatformBillingService.ComputeState(until, Now, 7).State);
        Assert.Equal("Grace", PlatformBillingService.ComputeState(until.AddSeconds(1), Now, 7).State);
    }

    [Fact]
    public void Extend_AppendsToARunningSubscription_ButRestartsAnExpiredOne()
    {
        // Still paid: the new month starts where the old one ends.
        Assert.Equal(Now.AddDays(10).AddMonths(1), PlatformBillingService.Extend(Now.AddDays(10), Now, 1));
        // Lapsed: the new month starts now — lapsed time is not eaten.
        Assert.Equal(Now.AddMonths(2), PlatformBillingService.Extend(Now.AddDays(-20), Now, 2));
        Assert.Equal(Now.AddMonths(1), PlatformBillingService.Extend(null, Now, 1));
    }

    /* ------------------------------------------------- manual payments */

    private Student AddStudent(
        Guid? tenantId = null, bool active = true, bool deleted = false,
        StudentRegistrationStatus status = StudentRegistrationStatus.Approved)
    {
        var student = new Student
        {
            TenantId = tenantId ?? _tenant.Id, FirstName = "S", LastName = "T",
            IsActive = active, IsDeleted = deleted, RegistrationStatus = status,
        };
        _db.Context.Set<Student>().Add(student);
        _db.Context.SaveChanges();
        return student;
    }

    [Fact]
    public async Task RecordManualPayment_ExtendsTenant_AndWritesAPaidRow()
    {
        _clock.UtcNow = Now;
        for (var i = 0; i < 50; i++) AddStudent();
        _tenant.SubscribedUntilUtc = Now.AddDays(-1); // in grace

        var result = await _service.RecordManualPaymentAsync(
            _tenant.Id, new RecordPlatformPaymentRequest(2, null, "InstaPay 12/3"));

        Assert.Equal(Now.AddMonths(2), _tenant.SubscribedUntilUtc);
        Assert.Equal("Active", result.Subscription.State);

        var payment = await _db.Context.Set<PlatformPayment>().SingleAsync();
        Assert.Equal(PlatformPaymentMethod.Manual, payment.Method);
        Assert.Equal(PlatformPaymentStatus.Paid, payment.Status);
        Assert.Equal(1000, payment.Amount); // 2 months × 50 students × default 10
        Assert.Equal(50, payment.StudentCount);
        Assert.Equal(10, payment.PricePerStudent);
        Assert.Equal("InstaPay 12/3", payment.Note);
        Assert.Equal(Now.AddMonths(2), payment.PaidUntilUtc);

        // The enforcement cache must not keep serving the stale "expired" answer.
        Assert.Contains(_tenant.Id, _cache.Invalidated);
    }

    [Fact]
    public async Task RecordManualPayment_RejectsOutOfRangeMonths()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.RecordManualPaymentAsync(_tenant.Id, new RecordPlatformPaymentRequest(0, null, null)));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.RecordManualPaymentAsync(_tenant.Id, new RecordPlatformPaymentRequest(25, null, null)));
    }

    [Fact]
    public async Task RecordManualPayment_ExplicitAmount_WinsOverTheComputedFee()
    {
        _clock.UtcNow = Now;
        AddStudent();

        await _service.RecordManualPaymentAsync(_tenant.Id, new RecordPlatformPaymentRequest(1, 300, null));

        var payment = await _db.Context.Set<PlatformPayment>().SingleAsync();
        Assert.Equal(300, payment.Amount);
        Assert.Equal(30000, payment.AmountCents);
        Assert.Equal(1, payment.StudentCount);
    }

    [Fact]
    public async Task SetPrice_PersistsAndResolvesThroughStatus()
    {
        for (var i = 0; i < 4; i++) AddStudent();

        await _service.SetPriceAsync(_tenant.Id, new SetTenantPriceRequest(7.5m));
        Assert.Equal(7.5m, _tenant.PricePerStudentEgp);

        var subscription = await _service.GetMySubscriptionAsync();
        Assert.Equal(7.5m, subscription.PricePerStudent);
        Assert.Equal(4, subscription.BillableStudents);
        Assert.Equal(30, subscription.MonthlyPrice); // 4 × 7.5

        await _service.SetPriceAsync(_tenant.Id, new SetTenantPriceRequest(null));
        Assert.Null(_tenant.PricePerStudentEgp);
        Assert.Equal(40, (await _service.GetMySubscriptionAsync()).MonthlyPrice); // back to default 10
        Assert.Contains(_tenant.Id, _cache.Invalidated);
    }

    [Fact]
    public async Task MonthlyFee_CountsOnlyBillableStudentsOfThisCenter()
    {
        AddStudent();
        AddStudent();
        AddStudent(active: false);                                    // archived
        AddStudent(deleted: true);                                    // deleted
        AddStudent(status: StudentRegistrationStatus.Pending);        // unapproved signup
        AddStudent(status: StudentRegistrationStatus.Rejected);
        AddStudent(tenantId: Guid.NewGuid());                         // another center

        var subscription = await _service.GetMySubscriptionAsync();

        Assert.Equal(2, subscription.BillableStudents);
        Assert.Equal(20, subscription.MonthlyPrice);
    }

    [Fact]
    public async Task SetPrice_RejectsNegative()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.SetPriceAsync(_tenant.Id, new SetTenantPriceRequest(-1)));
    }

    [Fact]
    public async Task Checkout_WithoutPlatformCredentials_Conflicts()
    {
        // PaymobEnabled is false in the options above → no online checkout.
        await Assert.ThrowsAsync<ConflictException>(() => _service.CreateCheckoutAsync());
    }

    /* ------------------------------------------------- doubles */

    private sealed class FakeSubscriptionCache : ISubscriptionStatusCache
    {
        public List<Guid> Invalidated { get; } = [];
        public Task<DateTime?> GetSubscribedUntilAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<DateTime?>(null);
        public void Invalidate(Guid tenantId) => Invalidated.Add(tenantId);
    }

    /// <summary>The manual-payment paths must never touch the gateway.</summary>
    private sealed class ThrowingGateway : IPaymentGateway
    {
        public Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(
            CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) =>
            throw new InvalidOperationException("Gateway should not be called in this test.");
        public string? ReadCallbackReference(string rawBody) => null;
        public GatewayCallbackResult? VerifyAndParseCallback(string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials) => null;
        public Task<RefundResult> RefundAsync(RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) =>
            throw new InvalidOperationException("Gateway should not be called in this test.");
    }

    public void Dispose() => _db.Dispose();
}
