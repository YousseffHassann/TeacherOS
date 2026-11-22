using TeacherOS.Application.Payments;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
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
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
    }

    private Task Subscribe(DateTime start) =>
        _service.SubscribeAsync(_student.Id, new SubscribeRequest(_plan.Id, start));

    [Fact]
    public async Task DeletePlan_Unassigned_RemovesFromAvailablePlans()
    {
        Assert.False(Assert.Single(await _service.GetPlansAsync()).IsAssigned);
        await _service.DeletePlanAsync(_plan.Id);
        Assert.Empty(await _service.GetPlansAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => _service.SubscribeAsync(
            _student.Id, new SubscribeRequest(_plan.Id, null)));
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.Paused)]
    [InlineData(SubscriptionStatus.Ended)]
    public async Task DeletePlan_AnyAssignmentStatus_BlocksDeletion(SubscriptionStatus status)
    {
        _db.Context.StudentSubscriptions.Add(new StudentSubscription
        {
            TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = _plan.Id,
            StartDateUtc = _clock.UtcNow, Status = status
        });
        await _db.Context.SaveChangesAsync();

        Assert.True(Assert.Single(await _service.GetPlansAsync()).IsAssigned);
        await Assert.ThrowsAsync<ConflictException>(() => _service.DeletePlanAsync(_plan.Id));
        Assert.Single(await _service.GetPlansAsync());
        Assert.Single(_db.Context.StudentSubscriptions);
    }

    [Fact]
    public async Task DeletePlan_AnotherCentersPlan_IsNotFoundAndRemainsIntact()
    {
        var other = new PaymentPlan { TenantId = Guid.NewGuid(), Name = "Other center", Amount = 100 };
        _db.Context.PaymentPlans.Add(other);
        await _db.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.DeletePlanAsync(other.Id));
        Assert.False(other.IsDeleted);
        Assert.Single(await _service.GetPlansAsync());
    }

    [Fact]
    public async Task DeletePlan_MissingPlan_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _service.DeletePlanAsync(Guid.NewGuid()));
    }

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

        // The row still lists the ended plan, flagged so the page can show it as ended.
        var row = Assert.Single(status.Subscriptions);
        Assert.Equal(SubscriptionStatus.Ended, row.Status);
        Assert.Equal(subscription.EndDateUtc, row.EndDateUtc);
    }

    [Fact]
    public async Task EndSubscription_Blocked_WhenBalanceOutstanding()
    {
        await Subscribe(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)); // Jun, Jul = 2400 due, unpaid
        var subscriptionId = _db.Context.StudentSubscriptions.Single().Id;

        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(
            () => _service.EndSubscriptionAsync(subscriptionId));

        // Still active — the block did not partially apply.
        Assert.Equal(SubscriptionStatus.Active, _db.Context.StudentSubscriptions.Single().Status);
    }

    [Fact]
    public async Task EndSubscription_Allowed_WhenSettled()
    {
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)); // Jul = 1200 due
        await Pay(1200);
        var subscriptionId = _db.Context.StudentSubscriptions.Single().Id;

        await _service.EndSubscriptionAsync(subscriptionId);

        var ended = _db.Context.StudentSubscriptions.Single();
        Assert.Equal(SubscriptionStatus.Ended, ended.Status);
        Assert.NotNull(ended.EndDateUtc);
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
    public async Task PerSessionPlan_SoleActivePlan_StaysCurrentThroughSilenceUntilAnUnpaidSessionIsAttended()
    {
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Per session", Amount = 100, BillingCycle = BillingCycle.PerSession };
        _db.Context.Add(plan);
        _db.Context.Add(new StudentSubscription { TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = plan.Id, StartDateUtc = _clock.UtcNow.AddMonths(-6) });
        _db.Context.Add(new PaymentTransaction { TenantId = _tenantId, StudentId = _student.Id, Amount = 100, PaymentDateUtc = _clock.UtcNow.AddDays(-10) });
        _db.Context.SaveChanges();

        // Nothing attended → nothing owed → current, and it does NOT lapse on silence
        // alone the way the old rolling-month gate did.
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
        _clock.UtcNow = _clock.UtcNow.AddMonths(2);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));

        // The 100 already paid covers the first attended session; a second, unpaid
        // session is what suspends the pass.
        Attend(daysAgo: 2);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
        Attend(daysAgo: 1);
        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));

        // Materials locking still follows the rolling month from the last payment.
        Assert.Equal(_clock.UtcNow.AddMonths(-2).AddDays(-10).AddMonths(1),
            await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    private Guid SubscribePerSession(int startDaysAgo, decimal amount, Guid? groupId = null)
    {
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Per session", Amount = amount, BillingCycle = BillingCycle.PerSession };
        _db.Context.Add(plan);
        var sub = new StudentSubscription
        {
            TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = plan.Id,
            GroupId = groupId, StartDateUtc = _clock.UtcNow.AddDays(-startDaysAgo)
        };
        _db.Context.Add(sub);
        _db.Context.SaveChanges();
        return sub.Id;
    }

    private void Attend(int daysAgo, AttendanceStatus status = AttendanceStatus.Present, Guid? groupId = null)
    {
        var session = new AttendanceSession
        {
            TenantId = _tenantId, GroupId = groupId ?? Guid.NewGuid(), SessionDateUtc = _clock.UtcNow.AddDays(-daysAgo)
        };
        _db.Context.Add(session);
        _db.Context.Add(new AttendanceRecord
        {
            AttendanceSessionId = session.Id, StudentId = _student.Id,
            Status = status, RecordedAtUtc = session.SessionDateUtc
        });
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task PerSessionPlan_UnpaidAttendedSessions_SuspendEvenAfterRecentPayment()
    {
        SubscribePerSession(startDaysAgo: 25, amount: 100);
        Attend(daysAgo: 20);
        Attend(daysAgo: 13);
        Attend(daysAgo: 6, AttendanceStatus.Late); // late still counts as attended

        // A recent payment is no longer enough on its own — it must cover the dues.
        await Pay(200);
        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));

        await Pay(100);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task PerSessionPlan_ChargesOnlyAttendedSessionsSinceSubscribing()
    {
        SubscribePerSession(startDaysAgo: 15, amount: 100);
        Attend(daysAgo: 45); // before the subscription started
        Attend(daysAgo: 10, AttendanceStatus.Absent);
        Attend(daysAgo: 5, AttendanceStatus.Excused);

        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));

        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(0, status.ExpectedTotal);
        Assert.Equal("Paid", status.Status);
    }

    [Fact]
    public async Task PerSessionPlan_StatusAccruesPerAttendedSession()
    {
        SubscribePerSession(startDaysAgo: 25, amount: 100);
        Attend(daysAgo: 40); // before subscribing — not charged
        Attend(daysAgo: 20);
        Attend(daysAgo: 13, AttendanceStatus.Late);
        Attend(daysAgo: 10, AttendanceStatus.Absent); // not attended — not charged
        Attend(daysAgo: 6);
        await Pay(200);

        var status = await _service.GetStudentStatusAsync(_student.Id);

        Assert.Equal("Partial", status.Status);
        Assert.Equal(300, status.ExpectedTotal);
        Assert.Equal(100, status.Balance);
        Assert.Equal(3, Assert.Single(status.Subscriptions).PeriodsElapsed);

        var overdue = await _service.GetOverdueAsync();
        var entry = Assert.Single(overdue);
        Assert.Equal(_student.Id, entry.StudentId);
        Assert.Equal(100, entry.Balance);
    }

    [Fact]
    public async Task PerSessionPlan_GroupScoped_ChargesOnlyThatGroupsSessions()
    {
        var groupA = Guid.NewGuid();
        var groupB = Guid.NewGuid();
        SubscribePerSession(startDaysAgo: 30, amount: 100, groupId: groupA);

        Attend(daysAgo: 20, groupId: groupA);
        Attend(daysAgo: 15, groupId: groupA);
        Attend(daysAgo: 10, groupId: groupB); // different group → not billed by this plan
        Attend(daysAgo: 5, groupId: groupB);

        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(200, status.ExpectedTotal); // only the two group-A sessions
        Assert.Equal(2, Assert.Single(status.Subscriptions).PeriodsElapsed);
        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));

        await Pay(200);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task PerSessionPlan_MixedWithMonthly_ScopedPlanIgnoresTheMonthlyGroupsSessions()
    {
        var monthlyGroup = Guid.NewGuid();
        var perSessionGroup = Guid.NewGuid();

        // Monthly plan (settled) plus a per-session plan scoped to a different group.
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)); // Jul, 1200
        SubscribePerSession(startDaysAgo: 20, amount: 100, groupId: perSessionGroup);

        // The student attends only the monthly group's sessions this period.
        Attend(daysAgo: 10, groupId: monthlyGroup);
        Attend(daysAgo: 3, groupId: monthlyGroup);
        await Pay(1200); // settles the monthly period

        // Per-session plan bills its own (empty) group only → no session dues, pass open.
        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(1200, status.ExpectedTotal);
        Assert.Equal(0, status.Balance);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task PerSessionPlan_GateAndOverdueListAgree()
    {
        var group = Guid.NewGuid();
        SubscribePerSession(startDaysAgo: 20, amount: 150, groupId: group);
        Attend(daysAgo: 10, groupId: group);
        Attend(daysAgo: 4, groupId: group); // 2 × 150 = 300 owed, nothing paid

        // Suspended at the door AND listed as overdue with the same balance.
        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));
        var overdue = await _service.GetOverdueAsync();
        Assert.Equal(300, Assert.Single(overdue).Balance);

        await Pay(300);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
        Assert.Empty(await _service.GetOverdueAsync());
    }

    [Fact]
    public async Task PerSessionPlan_EndedSubscription_StopsAccruing()
    {
        SubscribePerSession(startDaysAgo: 25, amount: 100);
        Attend(daysAgo: 20);

        var subscription = _db.Context.StudentSubscriptions.Single();
        subscription.Status = SubscriptionStatus.Ended;
        subscription.EndDateUtc = _clock.UtcNow.AddDays(-15);
        _db.Context.SaveChanges();

        Attend(daysAgo: 5); // after the subscription ended — not charged

        var status = await _service.GetStudentStatusAsync(_student.Id);
        Assert.Equal(100, status.ExpectedTotal);
        Assert.Equal(1, Assert.Single(status.Subscriptions).PeriodsElapsed);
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
    public async Task SubscribeBulk_Group_CoversActiveEnrollments_ScopedToGroup_SkipsSamePlan()
    {
        var group = new Group { TenantId = _tenantId, CourseId = Guid.NewGuid(), Name = "G" };
        var onPlan = new Student { TenantId = _tenantId, FirstName = "On", LastName = "Plan", EnrollmentDateUtc = _clock.UtcNow };
        var dropped = new Student { TenantId = _tenantId, FirstName = "Dr", LastName = "Opped", EnrollmentDateUtc = _clock.UtcNow };
        var otherPlanOnly = new Student { TenantId = _tenantId, FirstName = "Other", LastName = "Plan", EnrollmentDateUtc = _clock.UtcNow };
        var otherPlan = new PaymentPlan { TenantId = _tenantId, Name = "Other", Amount = 50, BillingCycle = BillingCycle.PerSession };
        _db.Context.AddRange(group, onPlan, dropped, otherPlanOnly, otherPlan);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = group.Id, StudentId = onPlan.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = group.Id, StudentId = otherPlanOnly.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = group.Id, StudentId = dropped.Id, EnrolledAtUtc = _clock.UtcNow, Status = GroupStudentStatus.Dropped });
        _db.Context.StudentSubscriptions.AddRange(
            new StudentSubscription { TenantId = _tenantId, StudentId = onPlan.Id, PaymentPlanId = _plan.Id, StartDateUtc = _clock.UtcNow },
            new StudentSubscription { TenantId = _tenantId, StudentId = otherPlanOnly.Id, PaymentPlanId = otherPlan.Id, StartDateUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var result = await _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(group.Id, null));

        // _student and otherPlanOnly are added (a different plan doesn't block); onPlan is
        // skipped; the dropped enrollment isn't a candidate at all.
        Assert.Equal(2, result.SubscribedCount);
        Assert.Equal(1, result.SkippedCount);
        var added = _db.Context.StudentSubscriptions
            .Where(s => s.PaymentPlanId == _plan.Id && s.GroupId == group.Id).Select(s => s.StudentId).ToList();
        Assert.Equal(new[] { _student.Id, otherPlanOnly.Id }.OrderBy(x => x), added.OrderBy(x => x));
        Assert.False(_db.Context.StudentSubscriptions.Any(s => s.StudentId == dropped.Id));

        await Assert.ThrowsAsync<TeacherOS.Application.Common.NotFoundException>(() =>
            _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(Guid.NewGuid(), null)));
    }

    [Fact]
    public async Task SubscribeBulk_Students_SubscribesListed_ValidatesInput()
    {
        var second = new Student { TenantId = _tenantId, FirstName = "Second", LastName = "S", EnrollmentDateUtc = _clock.UtcNow };
        var untouched = new Student { TenantId = _tenantId, FirstName = "Not", LastName = "Picked", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.AddRange(second, untouched);
        _db.Context.SaveChanges();

        var result = await _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(null, [_student.Id, second.Id]));

        Assert.Equal(2, result.SubscribedCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.False(_db.Context.StudentSubscriptions.Any(s => s.StudentId == untouched.Id));
        Assert.True(_db.Context.StudentSubscriptions.Where(s => s.PaymentPlanId == _plan.Id).All(s => s.GroupId == null));

        // Running again skips both instead of double-billing.
        var again = await _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(null, [_student.Id, second.Id]));
        Assert.Equal(0, again.SubscribedCount);
        Assert.Equal(2, again.SkippedCount);

        await Assert.ThrowsAsync<TeacherOS.Application.Common.NotFoundException>(() =>
            _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(null, [Guid.NewGuid()])));
        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(() =>
            _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(null, [])));
        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(() =>
            _service.SubscribeBulkAsync(_plan.Id, new BulkSubscribeRequest(Guid.NewGuid(), [_student.Id])));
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

    [Fact]
    public async Task CanAttendSession_OverlappingPerSessionSubs_RequirePrepayingBothCharges()
    {
        // A student on BOTH a center-wide (null-group) and a group-scoped per-session plan:
        // a session in group A accrues on both, so the scan gate must require both charges
        // prepaid — not just one — before admission.
        var groupA = Guid.NewGuid();
        SubscribePerSession(startDaysAgo: 7, amount: 100, groupId: null);
        SubscribePerSession(startDaysAgo: 7, amount: 100, groupId: groupA);
        await Pay(100); // only one session's worth of door cash

        Assert.False(await _service.CanAttendSessionAsync(_student.Id, groupA, sessionAlreadyAttended: false));

        await Pay(100); // total 200 now covers both per-session charges for the upcoming session
        Assert.True(await _service.CanAttendSessionAsync(_student.Id, groupA, sessionAlreadyAttended: false));
    }

    [Fact]
    public async Task Monthly_PaidThenFullyReversed_IsNoLongerCurrent()
    {
        // §9.1: a refund/void reversal (a negative transaction) must re-lock time-based gating,
        // not push the paid-through window forward by being the latest-dated row.
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)); // 1 period elapsed
        await Pay(1200);
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));

        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId,
            StudentId = _student.Id,
            Amount = -1200,
            PaymentDateUtc = _clock.UtcNow,
            PaymentMethod = "Paymob:refund",
            ReferenceNumber = "rf-1",
            GatewayTransactionId = "rf-1"
        });
        _db.Context.SaveChanges();

        Assert.False(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    // --- Online-only students: materials fail closed until a payment lands ---

    private void MakeOnlineOnly()
    {
        _student.IsOnlineOnly = true;
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task OnlineOnly_NoPlanNoPayment_IsFullyLocked()
    {
        // A center student with no footprint is free (null); an online-only
        // student is locked out of every lesson until they pay.
        MakeOnlineOnly();
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    [Fact]
    public async Task OnlineOnly_SubscriptionAlone_OpensNothing_FirstPaymentOpensTheWindow()
    {
        MakeOnlineOnly();
        await Subscribe(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        // The student stays fully locked until the first payment.
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));

        await Pay(1200);
        Assert.Equal(_clock.UtcNow.AddMonths(1), await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    [Fact]
    public async Task OnlineOnly_RefundReversal_RelocksEverything()
    {
        MakeOnlineOnly();
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        await Pay(1200);
        Assert.NotEqual(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));

        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId, StudentId = _student.Id, Amount = -1200, PaymentDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        // A refunded student keeps no materials at all.
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    // --- Center students: materials lock until paid, like online-only; the door pass doesn't ---

    [Fact]
    public async Task Center_NoPlanNoPayment_MaterialsStayOpen()
    {
        // No plan and no payments = a free student: nothing is locked.
        Assert.Null(await _service.GetPaidThroughUtcAsync(_student.Id));
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));
    }

    [Fact]
    public async Task Center_NewSubscription_LocksMaterials_ButNotTheDoorPass()
    {
        await Subscribe(_clock.UtcNow);

        // Lessons stay locked until the first payment...
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));
        // ...while the QR entry pass keeps covering the student from the start date.
        Assert.True(await _service.IsPaymentCurrentAsync(_student.Id));

        await Pay(1200);
        Assert.Equal(_clock.UtcNow.AddMonths(1), await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    [Fact]
    public async Task Center_PaidPerSession_OpensMaterialsForAMonth()
    {
        SubscribePerSession(startDaysAgo: 3, amount: 100, groupId: null);
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));

        await Pay(100);
        Assert.Equal(_clock.UtcNow.AddMonths(1), await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    [Fact]
    public async Task Center_RefundReversal_RelocksEverything()
    {
        await Subscribe(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        await Pay(1200);
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId, StudentId = _student.Id, Amount = -1200, PaymentDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    [Fact]
    public async Task OnlineOnly_SettledOneTimePlan_IsUnrestricted()
    {
        MakeOnlineOnly();
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Course", Amount = 500, BillingCycle = BillingCycle.OneTime };
        _db.Context.Add(plan);
        _db.Context.Add(new StudentSubscription
        {
            TenantId = _tenantId, StudentId = _student.Id, PaymentPlanId = plan.Id, StartDateUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();
        Assert.Equal(DateTime.MinValue, await _service.GetPaidThroughUtcAsync(_student.Id));

        await Pay(500);
        Assert.Null(await _service.GetPaidThroughUtcAsync(_student.Id));
    }

    public void Dispose() => _db.Dispose();
}
