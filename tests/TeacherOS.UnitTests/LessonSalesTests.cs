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

/// <summary>Builds the real entitlement rule over a test database.</summary>
public static class TestEntitlements
{
    public static LessonEntitlements Create(
        TestDb db, IClock clock, IPaymentService? payments = null, ILessonGateService? gates = null) =>
        new(db.Repo<GroupStudent>(), db.Repo<LessonEnrollment>(), db.Repo<Lesson>(),
            payments ?? new FakePaymentGate(),
            gates ?? new LessonGateService(db.Repo<GroupStudent>(), db.Repo<Lesson>(), db.Repo<LessonResource>(),
                db.Repo<LessonResourceWatch>(), db.Repo<Exam>(), db.Repo<ExamAttempt>(), clock),
            clock);
}

public sealed class FakeOnlinePaymentOptions(bool configured = true) : IOnlinePaymentOptions
{
    public Task<AvailablePaymentOptions> GetAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<bool> IsConfiguredAsync(CancellationToken ct = default) => Task.FromResult(configured);
}

/// <summary>A lesson treated as a course of its own: who may open it, how it is bought, and
/// that buying it never touches tuition.</summary>
public class LessonSalesTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakePaymentGate _payments = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Group _group;
    private readonly Student _member;   // in the lesson's group
    private readonly Student _outsider; // in no group at all
    private readonly Lesson _lesson;
    private readonly LessonEntitlements _entitlements;

    public LessonSalesTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Mechanics", GradeLevel = "G12" };
        _group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Saturday" };
        _member = NewStudent("Ali");
        _outsider = NewStudent("Omar");
        _lesson = new Lesson
        {
            TenantId = _tenantId, CourseId = course.Id, GroupId = _group.Id, Title = "Newton's laws",
            IsPublished = true, LessonDateUtc = _clock.UtcNow, Price = 80m
        };
        _db.Context.AddRange(subject, course, _group, _member, _outsider, _lesson);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = _group.Id, StudentId = _member.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();
        _entitlements = TestEntitlements.Create(_db, _clock, _payments);
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string name) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = name, LastName = "Test",
        EnrollmentDateUtc = _clock.UtcNow, GradeLevel = "G12"
    };

    private Lesson LoadLesson() =>
        _db.Context.Lessons.Where(l => l.Id == _lesson.Id).Select(l => l).ToList().Single();

    private void SetMode(LessonAccessMode mode)
    {
        _lesson.AccessMode = mode;
        _db.Context.SaveChanges();
    }

    private void Own(Student student, DateTime? expiresAtUtc = null)
    {
        var enrollment = new LessonEnrollment { TenantId = _tenantId, LessonId = _lesson.Id, StudentId = student.Id };
        enrollment.Grant(LessonEnrollmentSource.Staff, null, _clock.UtcNow);
        enrollment.ExpiresAtUtc = expiresAtUtc;
        _db.Context.LessonEnrollments.Add(enrollment);
        _db.Context.SaveChanges();
    }

    private Task Open(Student student) => _entitlements.EnsureStudentCanOpenAsync(LoadLesson(), student.Id);

    [Fact]
    public async Task GroupsMode_KeepsTodaysRule_MemberIn_OutsiderOut()
    {
        await Open(_member);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_outsider));
    }

    [Fact]
    public async Task GroupsOrPurchase_MemberStillIn_OutsiderInOnceEnrolled()
    {
        SetMode(LessonAccessMode.GroupsOrPurchase);
        await Open(_member);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_outsider));

        Own(_outsider);
        await Open(_outsider);
    }

    [Fact]
    public async Task PurchaseOnly_EvenGroupMembersEnroll()
    {
        SetMode(LessonAccessMode.PurchaseOnly);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_member));

        Own(_member);
        await Open(_member);
        Assert.Equal(new[] { _member.Id }, await _entitlements.AudienceAsync(LoadLesson()));
    }

    [Fact]
    public async Task Owner_IsNotHeldByTheTuitionWindow()
    {
        // Tuition lapsed before the lesson: the member's group access is locked...
        _payments.PaidThroughUtc = _clock.UtcNow.AddDays(-10);
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_member));

        // ...but a lesson they bought is theirs regardless.
        Own(_member);
        await Open(_member);
    }

    [Fact]
    public async Task ExpiredEnrollment_ClosesTheLessonAgain()
    {
        SetMode(LessonAccessMode.PurchaseOnly);
        Own(_outsider, expiresAtUtc: _clock.UtcNow.AddDays(3));
        await Open(_outsider);

        _clock.UtcNow = _clock.UtcNow.AddDays(4);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_outsider));
    }

    [Fact]
    public void Grant_RenewingEarly_ExtendsFromTheCurrentEnd()
    {
        var now = _clock.UtcNow;
        var enrollment = new LessonEnrollment();
        enrollment.Grant(LessonEnrollmentSource.Online, 30, now);
        Assert.Equal(now.AddDays(30), enrollment.ExpiresAtUtc);

        enrollment.Grant(LessonEnrollmentSource.Online, 30, now.AddDays(10));
        Assert.Equal(now.AddDays(60), enrollment.ExpiresAtUtc); // no paid day lost

        enrollment.Grant(LessonEnrollmentSource.Code, 30, now.AddDays(100)); // lapsed: starts over
        Assert.Equal(now.AddDays(130), enrollment.ExpiresAtUtc);
        Assert.Equal(now.AddDays(100), enrollment.EnrolledAtUtc);
    }

    [Fact]
    public async Task LessonPurchases_NeverSettleTuition()
    {
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Monthly", Amount = 300m };
        _db.Context.AddRange(plan,
            new StudentSubscription { TenantId = _tenantId, StudentId = _member.Id, PaymentPlanId = plan.Id, StartDateUtc = _clock.UtcNow },
            new PaymentTransaction
            {
                TenantId = _tenantId, StudentId = _member.Id, LessonId = _lesson.Id, Amount = 80m, PaymentDateUtc = _clock.UtcNow
            });
        _db.Context.SaveChanges();
        var payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());

        var status = await payments.GetStudentStatusAsync(_member.Id);
        Assert.Equal(300m, status.Balance); // the 80 bought the lesson, not the month
        Assert.Equal(DateTime.MinValue, await payments.GetPaidThroughUtcAsync(_member.Id)); // no tuition paid yet
    }

    // --- Unlock codes ---

    private LessonStoreService StoreFor(Student student) => new(
        _db.Repo<Student>(), _db.Repo<Lesson>(), _db.Repo<LessonCode>(), _db.Repo<LessonEnrollment>(),
        _entitlements, new FakeOnlinePaymentOptions(), TestImageUrls.Create(), _db.UnitOfWork,
        new FakeCurrentUser { TenantId = _tenantId, UserId = student.UserId, Roles = [RoleNames.Student] },
        _clock, new RedeemLessonCodeRequestValidator());

    private LessonSalesService Sales() => new(
        _db.Repo<Lesson>(), _db.Repo<LessonEnrollment>(), _db.Repo<LessonCode>(), _db.Repo<Student>(),
        _db.Repo<PaymentTransaction>(), new FakeOnlinePaymentOptions(), _db.UnitOfWork, _clock,
        new UpdateLessonSaleRequestValidator(), new EnrollInLessonRequestValidator(), new GenerateLessonCodesRequestValidator());

    [Fact]
    public async Task Codes_AreSingleUse_AndForgivingToType()
    {
        await Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, 30));
        var code = Assert.Single(await Sales().GenerateCodesAsync(_lesson.Id, new GenerateLessonCodesRequest(1, "Desk")));
        Assert.Matches("^[A-Z2-9]{5}-[A-Z2-9]{5}$", code.Code);

        // Lower case, spaces instead of the dash: still the same card.
        var typed = code.Code.ToLowerInvariant().Replace("-", " ");
        var redeemed = await StoreFor(_outsider).RedeemCodeAsync(new RedeemLessonCodeRequest(typed));
        Assert.Equal(_lesson.Id, redeemed.LessonId);
        Assert.Equal(_clock.UtcNow.AddDays(30), redeemed.AccessExpiresAtUtc);
        await Open(_outsider);

        await Assert.ThrowsAsync<ConflictException>(() =>
            StoreFor(_member).RedeemCodeAsync(new RedeemLessonCodeRequest(code.Code)));
        Assert.NotNull(Assert.Single(await Sales().GetCodesAsync(_lesson.Id)).RedeemedAtUtc);
    }

    [Fact]
    public async Task UnknownCode_IsRejected()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            StoreFor(_outsider).RedeemCodeAsync(new RedeemLessonCodeRequest("ABCDE-FGHJK")));
        Assert.Empty(_db.Context.LessonEnrollments);
    }

    // --- Staff ---

    [Fact]
    public async Task StaffEnrollment_WithCash_IsLessonRevenue()
    {
        await Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, null));

        var sales = await Sales().EnrollAsync(_lesson.Id, new EnrollInLessonRequest(_outsider.Id, 80m, null));

        var buyer = Assert.Single(sales.Buyers);
        Assert.True(buyer.IsActive);
        Assert.Equal(LessonEnrollmentSource.Staff, buyer.Source);
        Assert.Equal(80m, sales.Revenue);
        var payment = Assert.Single(_db.Context.PaymentTransactions);
        Assert.Equal(_lesson.Id, payment.LessonId);
        await Open(_outsider);

        sales = await Sales().RevokeAsync(_lesson.Id, buyer.EnrollmentId);
        Assert.Equal(0, sales.ActiveCount);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Open(_outsider));
    }

    [Fact]
    public async Task PlatformAdmin_SetsTheSale_ButCannotEnrollAnotherCentersStudent()
    {
        var stranger = NewStudent("Mona");
        stranger.TenantId = Guid.NewGuid();
        _db.Context.Add(stranger);
        _db.Context.SaveChanges();
        _db.TenantProvider.TenantId = null; // a platform admin belongs to no center and sees them all
        _db.TenantProvider.BypassTenantScope = true;

        var sales = await Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, null));
        Assert.Equal(LessonAccessMode.PurchaseOnly, sales.AccessMode);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Sales().EnrollAsync(_lesson.Id, new EnrollInLessonRequest(stranger.Id, 80m, null)));
        Assert.Empty(_db.Context.LessonEnrollments);
        Assert.Empty(_db.Context.PaymentTransactions);

        Assert.Single((await Sales().EnrollAsync(_lesson.Id, new EnrollInLessonRequest(_outsider.Id, null, null))).Buyers);
    }

    [Fact]
    public async Task SellingRequiresAPrice()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, null, null)));
    }

    // --- Store ---

    [Fact]
    public async Task Store_OffersWhatTheStudentCannotOpenYet()
    {
        SetMode(LessonAccessMode.GroupsOrPurchase);

        // The member already has it through the group; the outsider is offered it.
        Assert.Empty(await StoreFor(_member).GetOffersAsync());
        var offer = Assert.Single(await StoreFor(_outsider).GetOffersAsync());
        Assert.Equal(80m, offer.Price);
        Assert.False(offer.IsOwned);

        // Bought: no longer on offer, but its page still loads as owned.
        Own(_outsider);
        Assert.Empty(await StoreFor(_outsider).GetOffersAsync());
        Assert.True((await StoreFor(_outsider).GetOfferAsync(_lesson.Id)).IsOwned);
    }

    [Fact]
    public async Task Store_OnlineOnlyStudentsSeeTheOnlinePrice()
    {
        var sales = await Sales().UpdateAsync(_lesson.Id,
            new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, null, 55m));
        Assert.Equal(80m, sales.Price);
        Assert.Equal(55m, sales.OnlinePrice);

        Assert.Equal(80m, Assert.Single(await StoreFor(_outsider).GetOffersAsync()).Price);
        _outsider.IsOnlineOnly = true;
        _db.Context.SaveChanges();
        Assert.Equal(55m, Assert.Single(await StoreFor(_outsider).GetOffersAsync()).Price);
        Assert.Equal(55m, (await StoreFor(_outsider).GetOfferAsync(_lesson.Id)).Price);

        // Cleared: one price for everyone again.
        sales = await Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, null));
        Assert.Null(sales.OnlinePrice);
        Assert.Equal(80m, Assert.Single(await StoreFor(_outsider).GetOffersAsync()).Price);
    }

    [Fact]
    public async Task OnlinePrice_MustBePositive()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            Sales().UpdateAsync(_lesson.Id, new UpdateLessonSaleRequest(LessonAccessMode.PurchaseOnly, 80m, null, 0m)));
    }

    [Fact]
    public async Task Store_HidesOtherGrades()
    {
        SetMode(LessonAccessMode.PurchaseOnly);
        _outsider.GradeLevel = "G10";
        _db.Context.SaveChanges();

        Assert.Empty(await StoreFor(_outsider).GetOffersAsync());
    }
}
