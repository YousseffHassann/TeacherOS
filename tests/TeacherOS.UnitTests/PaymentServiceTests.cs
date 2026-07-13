using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class PaymentServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new(); // 2026-07-05
    private readonly PaymentService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly PaymentPlan _plan;

    public PaymentServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _student = new Student { TenantId = _tenantId, FirstName = "Ali", LastName = "A", EnrollmentDateUtc = _clock.UtcNow };
        _plan = new PaymentPlan { TenantId = _tenantId, Name = "Monthly 1200", Amount = 1200, BillingCycle = BillingCycle.Monthly };
        _db.Context.AddRange(_student, _plan);
        _db.Context.SaveChanges();

        _service = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
    }

    private Task Subscribe(DateTime start) =>
        _service.SubscribeAsync(_student.Id, new SubscribeRequest(_plan.Id, start));

    private Task Pay(decimal amount, Guid? subscriptionId = null) =>
        _service.RecordAsync(new RecordPaymentRequest(_student.Id, subscriptionId, amount, "Cash", null, null));

    [Fact]
    public async Task NoSubscription_StatusIsNoPlan()
    {
        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal("NoPlan", status.Status);
        Assert.Equal(0, status.Balance);
    }

    [Fact]
    public async Task ThreeMonthsElapsed_NothingPaid_IsUnpaidWithFullBalance()
    {
        await Subscribe(new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc)); // May, Jun, Jul = 3 periods

        var status = await _service.GetStudentStatusAsync(_student.Id);

        Assert.Equal("Unpaid", status.Status);
        Assert.Equal(3600, status.ExpectedTotal);
        Assert.Equal(3600, status.Balance);
    }

    [Fact]
    public async Task PartialPayment_IsPartial_AndBalanceCorrect()
    {
        await Subscribe(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)); // Jun, Jul = 2 periods
        await Pay(1200);

        var status = await _service.GetStudentStatusAsync(_student.Id);

        Assert.Equal("Partial", status.Status);
        Assert.Equal(2400, status.ExpectedTotal);
        Assert.Equal(1200, status.Balance);
    }

    [Fact]
    public async Task FullyPaid_IsPaid_AndNotInOverdueList()
    {
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)); // Jul only
        await Pay(1200);

        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal("Paid", status.Status);

        var overdue = await _service.GetOverdueAsync();
        Assert.Empty(overdue);
    }

    [Fact]
    public async Task OverdueList_ContainsUnpaidStudents_SortedByBalance()
    {
        await Subscribe(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        var overdue = await _service.GetOverdueAsync();

        var entry = Assert.Single(overdue);
        Assert.Equal(_student.Id, entry.StudentId);
        Assert.Equal(2400, entry.Balance);
    }

    [Fact]
    public async Task EndedSubscription_StopsAccruing()
    {
        await Subscribe(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        var subscription = _db.Context.StudentSubscriptions.Single();
        subscription.Status = SubscriptionStatus.Ended;
        subscription.EndDateUtc = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc); // Mar, Apr = 2 periods
        _db.Context.SaveChanges();

        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(2400, status.ExpectedTotal);
    }

    [Fact]
    public async Task QuarterlyPlan_AccruesPerQuarter()
    {
        var quarterly = new PaymentPlan { TenantId = _tenantId, Name = "Quarterly", Amount = 3000, BillingCycle = BillingCycle.Quarterly };
        _db.Context.PaymentPlans.Add(quarterly);
        _db.Context.SaveChanges();
        await _service.SubscribeAsync(_student.Id, new SubscribeRequest(quarterly.Id, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)));

        // Mar..Jul = 5 months → 2 quarters
        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(6000, status.ExpectedTotal);
    }

    [Fact]
    public async Task DuplicateActiveSubscription_IsRejected()
    {
        await Subscribe(_clock.UtcNow);
        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(() => Subscribe(_clock.UtcNow));
    }

    [Fact]
    public async Task PaidThrough_PerSessionPlan_UsesRollingMonthFromLastPayment()
    {
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Per session", Amount = 100, BillingCycle = BillingCycle.PerSession };
        _db.Context.Add(plan);
        _db.Context.Add(new StudentSubscription { TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = plan.Id, StartDateUtc = _clock.UtcNow.AddMonths(-6) });
        _db.Context.Add(new PaymentTransaction { TenantId = _tenantId, StudentId = _student.Id, Amount = 100, PaymentDateUtc = _clock.UtcNow.AddDays(-10) });
        _db.Context.SaveChanges();

        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
        Assert.Equal(_clock.UtcNow.AddDays(-10).AddMonths(1), await _service.GetPaidThroughUtcAsync(_student.Id));

        _clock.UtcNow = _clock.UtcNow.AddMonths(2); // long silence → lapsed
        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task PaidThrough_SettledOneTimePlan_IsUnrestricted()
    {
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Course", Amount = 900, BillingCycle = BillingCycle.OneTime };
        _db.Context.Add(plan);
        _db.Context.Add(new StudentSubscription { TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = plan.Id, StartDateUtc = _clock.UtcNow.AddMonths(-9) });
        _db.Context.Add(new PaymentTransaction { TenantId = _tenantId, StudentId = _student.Id, Amount = 900, PaymentDateUtc = _clock.UtcNow.AddMonths(-8) });
        _db.Context.SaveChanges();

        Assert.Null(await _service.GetPaidThroughUtcAsync(_student.Id));
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task SubscribeAll_CoversUnplannedActiveStudents_SkipsOthers()
    {
        var planned = new Student { TenantId = _tenantId, FirstName = "Has", LastName = "Plan", EnrollmentDateUtc = _clock.UtcNow };
        var inactive = new Student { TenantId = _tenantId, FirstName = "In", LastName = "Active", IsActive = false, EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.AddRange(planned, inactive);
        _db.Context.Add(new StudentSubscription { TenantId = _tenantId, StudentId = planned.Id, PaymentPlanId = _plan.Id, StartDateUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var result = await _service.SubscribeAllAsync(_plan.Id);

        // _student (from setup) is the only active student without a plan.
        Assert.Equal(1, result.SubscribedCount);
        Assert.Equal(1, result.SkippedCount); // planned; the inactive one is not counted at all
        Assert.True(_db.Context.StudentSubscriptions.Any(s => s.StudentId == _student.Id && s.PaymentPlanId == _plan.Id));
        Assert.False(_db.Context.StudentSubscriptions.Any(s => s.StudentId == inactive.Id));

        // Idempotent: running again subscribes nobody new.
        var again = await _service.SubscribeAllAsync(_plan.Id);
        Assert.Equal(0, again.SubscribedCount);
    }

    [Fact]
    public async Task RecordBulk_CreatesOneTransactionPerStudent()
    {
        var second = new Student { TenantId = _tenantId, FirstName = "Second", LastName = "S", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Add(second);
        _db.Context.SaveChanges();

        var result = await _service.RecordBulkAsync(new RecordBulkPaymentRequest(
            [_student.Id, second.Id], 250, "Cash", null, null));

        Assert.Equal(2, result.RecordedCount);
        Assert.Equal(500, result.TotalAmount);
        Assert.Equal(2, _db.Context.PaymentTransactions.Count(t => t.Amount == 250));

        await Assert.ThrowsAsync<TeacherOS.Application.Common.NotFoundException>(() => _service.RecordBulkAsync(
            new RecordBulkPaymentRequest([Guid.NewGuid()], 250, "Cash", null, null)));
        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(() => _service.RecordBulkAsync(
            new RecordBulkPaymentRequest([], 250, "Cash", null, null)));
    }

    public void Dispose() => _db.Dispose();
}
