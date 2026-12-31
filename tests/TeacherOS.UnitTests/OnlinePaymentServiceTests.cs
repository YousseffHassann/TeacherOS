using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class OnlinePaymentServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _studentUserId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Student _studentA;   // caller's own / linked child, owes 1200
    private readonly Student _studentB;   // unrelated, no balance
    private readonly PaymentService _payments;
    private readonly FakeGateway _gateway = new();

    private readonly FakeGateway _kashier = new() { CheckoutUrl = "https://kashier/x" };
    private readonly KashierOptions _kashierOptions = new() { Enabled = true };

    private sealed class FakeGateway : IKashierGateway
    {
        public string CheckoutUrl { get; init; } = "https://checkout/x";
        public CreatePaymentIntentRequest? LastRequest;
        public List<CreateKioskCodeRequest> KioskRequests { get; } = [];
        public DateTime? KioskExpiry;
        public Task<KioskCodeResult> CreateKioskCodeAsync(CreateKioskCodeRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
        {
            KioskRequests.Add(request);
            return Task.FromResult(new KioskCodeResult($"CODE{KioskRequests.Count}", KioskExpiry, "korder"));
        }
        public Task<GatewayCallbackResult?> FindCompletedPaymentAsync(string specialReference, PaymentGatewayCredentials credentials, CancellationToken ct = default) => Task.FromResult<GatewayCallbackResult?>(null);
        public Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
        {
            LastRequest = request;
            return Task.FromResult(new CreatePaymentIntentResult(CheckoutUrl, "cs_x", "intent_x", "order_x"));
        }
        public string? ReadCallbackReference(string rawBody) => null;
        public GatewayCallbackResult? VerifyAndParseCallback(string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials) => null;
        public Task<RefundResult> RefundAsync(RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) => Task.FromResult(new RefundResult(false, null, null));
    }

    private sealed class FakeCredProvider : IPaymentGatewayCredentialProvider
    {
        private static readonly PaymentGatewayCredentials Creds = new(
            PaymentProvider.Paymob, PaymentEnvironment.Test, "egy_sk_test_x", "egy_pk_test_x",
            "hmac", null, null, [100200], null);
        public Task<PaymentGatewayCredentials?> GetForCurrentTenantAsync(PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default) => Task.FromResult<PaymentGatewayCredentials?>(Creds);
        public Task<PaymentGatewayCredentials?> GetForTenantAsync(Guid tenantId, PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default) => Task.FromResult<PaymentGatewayCredentials?>(Creds);
    }

    public OnlinePaymentServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _studentA = new Student { TenantId = _tenantId, UserId = _studentUserId, FirstName = "Ali", LastName = "A", EnrollmentDateUtc = _clock.UtcNow };
        _studentB = new Student { TenantId = _tenantId, FirstName = "Beta", LastName = "B", EnrollmentDateUtc = _clock.UtcNow };
        var plan = new PaymentPlan { TenantId = _tenantId, Name = "Monthly", Amount = 1200, BillingCycle = BillingCycle.Monthly };
        var parent = new Parent { TenantId = _tenantId, UserId = _parentUserId, FirstName = "Dad", LastName = "A" };
        _db.Context.AddRange(_studentA, _studentB, plan, parent);
        _db.Context.Add(new StudentParent { TenantId = _tenantId, StudentId = _studentA.Id, ParentId = parent.Id });
        _db.Context.Add(new StudentSubscription
        {
            TenantId = _tenantId, StudentId = _studentA.Id, PaymentPlanId = plan.Id,
            StartDateUtc = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc) // 1 period → owes 1200
        });
        _db.Context.Add(new PaymobAccount
        {
            TenantId = _tenantId, Provider = PaymentProvider.Paymob, Environment = PaymentEnvironment.Test,
            IsEnabled = true, PublicKey = "egy_pk_test_x", SecretKeyEncrypted = "enc", HmacSecretEncrypted = "enc",
            CardIntegrationId = 100200
        });
        _db.Context.SaveChanges();

        _payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
    }

    private OnlinePaymentService ServiceAs(FakeCurrentUser user) => new(
        _db.Repo<Student>(), _db.Repo<Parent>(), _db.Repo<StudentParent>(),
        _db.Repo<PaymentIntent>(),
        _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), TestEntitlements.Create(_db, _clock),
        _payments,
        new OnlinePaymentOptions(_db.Repo<PaymobAccount>(), _db.Repo<KashierAccount>(), user, Options.Create(_kashierOptions)),
        _gateway, _kashier, new FakeCredProvider(),
        user, _clock, _db.UnitOfWork,
        Options.Create(new AppOptions { PublicWebUrl = "https://center.example" }));

    private FakeCurrentUser Student() => new() { TenantId = _tenantId, UserId = _studentUserId, Roles = [RoleNames.Student] };
    private FakeCurrentUser Parent() => new() { TenantId = _tenantId, UserId = _parentUserId, Roles = [RoleNames.Parent] };
    private FakeCurrentUser Teacher() => new() { TenantId = _tenantId, UserId = Guid.NewGuid(), Roles = [RoleNames.Teacher] };
    private FakeCurrentUser PlatformAdmin() => new() { TenantId = _tenantId, UserId = Guid.NewGuid(), Roles = [RoleNames.PlatformAdmin] };

    [Fact]
    public async Task Student_ResolvesOwnProfile_IgnoringSuppliedId()
    {
        // A student passes another student's id; the guard must ignore it and resolve self.
        var ctx = await ServiceAs(Student()).GetPayableContextAsync(_studentB.Id);

        Assert.Equal(_studentA.Id, ctx.StudentId);
        Assert.Equal(1200, ctx.OutstandingBalance);
        Assert.True(ctx.CanPayOnline);
    }

    [Fact]
    public async Task Parent_LinkedChild_Ok_UnlinkedChild_Forbidden()
    {
        Assert.Equal(_studentA.Id, (await ServiceAs(Parent()).GetPayableContextAsync(_studentA.Id)).StudentId);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(Parent()).GetPayableContextAsync(_studentB.Id));
    }

    [Fact]
    public async Task PlatformAdmin_IsRefusedOnEveryEntryPoint()
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(PlatformAdmin()).GetPayableContextAsync(_studentA.Id));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(PlatformAdmin()).CreateCheckoutAsync(new CreateCheckoutRequest(_studentA.Id, true)));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(PlatformAdmin()).GetPayerPaymentsAsync(_studentA.Id));
    }

    [Fact]
    public async Task PayerPayments_Student_SeesOwnStatusAndHistory()
    {
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId, StudentId = _studentA.Id, Amount = 500,
            PaymentDateUtc = _clock.UtcNow, PaymentMethod = "Cash"
        });
        _db.Context.SaveChanges();

        // A student passes another student's id; the guard must ignore it and resolve self.
        var result = await ServiceAs(Student()).GetPayerPaymentsAsync(_studentB.Id);

        Assert.Equal(_studentA.Id, result.StudentId);
        Assert.Equal(1200, result.ExpectedTotal);
        Assert.Equal(500, result.PaidTotal);
        Assert.Equal(700, result.OutstandingBalance);
        Assert.Equal("Partial", result.Status);
        Assert.True(result.CanPayOnline);
        Assert.Single(result.Subscriptions);
        var tx = Assert.Single(result.Transactions);
        Assert.Equal(500, tx.Amount);
    }

    [Fact]
    public async Task PayerPayments_Parent_UnlinkedChild_Forbidden()
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(Parent()).GetPayerPaymentsAsync(_studentB.Id));
    }

    [Fact]
    public async Task CreateCheckout_ComputesAmountServerSide_AndPersistsPendingIntent()
    {
        var result = await ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(_studentB.Id, ConsentAcknowledged: true));

        Assert.Equal("https://checkout/x", result.CheckoutUrl);
        Assert.Equal(1200, result.Amount);
        // Amount is the server-computed balance in cents — never client-supplied.
        Assert.Equal(120000, _gateway.LastRequest!.AmountCents);

        var intent = Assert.Single(_db.Context.PaymentIntents.ToList());
        Assert.Equal(PaymentIntentStatus.Pending, intent.Status);
        Assert.Equal(120000, intent.IntendedAmountCents);
        Assert.Equal(_studentA.Id, intent.StudentId);         // resolved self, not the passed id
        Assert.Equal("order_x", intent.GatewayOrderId);        // captured for the §9.9 webhook binding
    }

    [Fact]
    public async Task CreateCheckout_RequiresConsent()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(null, ConsentAcknowledged: false)));
    }

    [Fact]
    public async Task CreateCheckout_NoBalance_Throws()
    {
        // Teacher starts a pay link for studentB, who owes nothing.
        await Assert.ThrowsAsync<ConflictException>(() =>
            ServiceAs(Teacher()).CreateCheckoutAsync(new CreateCheckoutRequest(_studentB.Id, ConsentAcknowledged: true)));
    }

    [Fact]
    public async Task GetStatus_ReturnsIntentStatus_ForAuthorizedPayer()
    {
        var created = await ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(null, true));
        var status = await ServiceAs(Student()).GetStatusAsync(created.Reference);

        Assert.Equal("Pending", status.Status);
        Assert.Equal(1200, status.Amount);
    }

    [Fact]
    public async Task GetStatus_OfAnotherStudentsPayment_IsNotFound()
    {
        var other = new PaymentIntent { TenantId = _tenantId, StudentId = _studentB.Id, SpecialReference = "theirs", Amount = 1, KioskCode = "778899" };
        _db.Context.Add(other);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(() => ServiceAs(Student()).GetStatusAsync("theirs"));
        Assert.Equal("778899", (await ServiceAs(Teacher()).GetStatusAsync("theirs")).KioskCode);
    }

    [Fact]
    public async Task LessonCheckout_ChargesOnlineOnlyStudentsTheOnlinePrice()
    {
        var lesson = new TeacherOS.Domain.Lessons.Lesson
        {
            TenantId = _tenantId, CourseId = Guid.NewGuid(), Title = "Newton's laws", IsPublished = true,
            AccessMode = TeacherOS.Domain.Lessons.LessonAccessMode.PurchaseOnly, Price = 80m, OnlinePrice = 60m
        };
        _db.Context.Add(lesson);
        _db.Context.SaveChanges();

        var center = await ServiceAs(Student()).CreateLessonCheckoutAsync(new CreateLessonCheckoutRequest(lesson.Id, null, true));
        Assert.Equal(80m, center.Amount);

        _studentA.IsOnlineOnly = true;
        _db.Context.SaveChanges();
        var online = await ServiceAs(Student()).CreateLessonCheckoutAsync(new CreateLessonCheckoutRequest(lesson.Id, null, true));
        Assert.Equal(60m, online.Amount);
        Assert.Equal(6000, _gateway.LastRequest!.AmountCents);

        // No online price: everyone pays the center price.
        lesson.OnlinePrice = null;
        _db.Context.SaveChanges();
        Assert.Equal(80m, (await ServiceAs(Student()).CreateLessonCheckoutAsync(new CreateLessonCheckoutRequest(lesson.Id, null, true))).Amount);
    }

    // --- Kashier alongside Paymob ---

    private KashierAccount ConnectKashier(PaymentEnvironment environment = PaymentEnvironment.Test, bool kioskOnly = false)
    {
        var account = new KashierAccount
        {
            TenantId = _tenantId, Environment = environment, IsEnabled = true, MerchantId = "MID-1-1",
            SecretKeyEncrypted = "enc", ApiKeyEncrypted = "enc",
            CardEnabled = !kioskOnly, WalletEnabled = !kioskOnly, KioskEnabled = true
        };
        _db.Context.Add(account);
        _db.Context.SaveChanges();
        return account;
    }

    private Task<PaymentInitiationDto> PayAtKiosk(string? mobile = "01012345678") =>
        ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(null, true, OnlinePaymentChannel.Kiosk, mobile));

    [Fact]
    public async Task Options_ListEveryConnectedProvider()
    {
        ConnectKashier();

        var result = await ServiceAs(Student()).GetPaymentOptionsAsync(null, null);

        Assert.Equal(
            [OnlinePaymentChannel.Paymob, OnlinePaymentChannel.Kashier, OnlinePaymentChannel.Kiosk],
            result.Options.Select(o => o.Channel));
        Assert.Equal([OnlinePaymentMethod.Card, OnlinePaymentMethod.Wallet], result.Options[1].Methods);
        Assert.Null(result.OpenKioskPayment);
    }

    [Fact]
    public async Task Options_NeverOfferASandboxNextToALiveAccount()
    {
        ConnectKashier(PaymentEnvironment.Live); // Paymob is only connected in Test

        var result = await ServiceAs(Student()).GetPaymentOptionsAsync(null, null);

        Assert.DoesNotContain(result.Options, o => o.Channel == OnlinePaymentChannel.Paymob);
        await ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(null, true));
        Assert.Equal(PaymentEnvironment.Live, Assert.Single(_db.Context.PaymentIntents.ToList()).Environment);
    }

    [Fact]
    public async Task Options_HideKashier_WhileItIsSwitchedOff()
    {
        ConnectKashier();
        _kashierOptions.Enabled = false;

        var result = await ServiceAs(Student()).GetPaymentOptionsAsync(null, null);

        Assert.Equal(OnlinePaymentChannel.Paymob, Assert.Single(result.Options).Channel);
        await Assert.ThrowsAsync<ConflictException>(() => PayAtKiosk());
    }

    [Fact]
    public async Task Options_OfUnlinkedChild_Forbidden()
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ServiceAs(Parent()).GetPaymentOptionsAsync(_studentB.Id, null));
    }

    [Fact]
    public async Task KashierCheckout_GoesToKashier_WithTheCentersMethods()
    {
        ConnectKashier();

        var result = await ServiceAs(Student()).CreateCheckoutAsync(
            new CreateCheckoutRequest(null, true, OnlinePaymentChannel.Kashier));

        Assert.Equal("https://kashier/x", result.CheckoutUrl);
        Assert.Null(_gateway.LastRequest);
        var request = _kashier.LastRequest!;
        Assert.Equal([OnlinePaymentMethod.Card, OnlinePaymentMethod.Wallet], request.AllowedMethods!);
        Assert.Equal("https://center.example/api/v1/payments/kashier/webhook", request.NotificationUrl);
        Assert.Equal($"https://center.example/api/v1/payments/kashier/return/{result.Reference}", request.RedirectionUrl);
        Assert.Equal(PaymentProvider.Kashier, Assert.Single(_db.Context.PaymentIntents.ToList()).Provider);
    }

    [Fact]
    public async Task NoChannel_StillMeansPaymob_ForOlderClients()
    {
        ConnectKashier();
        var result = await ServiceAs(Student()).CreateCheckoutAsync(new CreateCheckoutRequest(null, true));
        Assert.Equal("https://checkout/x", result.CheckoutUrl);
        Assert.Contains("/payments/paymob/webhook", _gateway.LastRequest!.NotificationUrl);
    }

    [Fact]
    public async Task Kiosk_StoresTheCode_AndTheStatusPageShowsIt()
    {
        ConnectKashier(kioskOnly: true);
        _kashier.KioskExpiry = _clock.UtcNow.AddHours(24);

        var result = await PayAtKiosk("+20 101 234 5678");

        Assert.Null(result.CheckoutUrl);
        var request = Assert.Single(_kashier.KioskRequests);
        Assert.Equal("01012345678", request.MobileNumber);
        Assert.Equal(120000, request.AmountCents); // the server's balance, never the client's
        var status = await ServiceAs(Student()).GetStatusAsync(result.Reference);
        Assert.Equal("Pending", status.Status);
        Assert.Equal("CODE1", status.KioskCode);
        Assert.Equal(_clock.UtcNow.AddHours(24), status.KioskCodeExpiresAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("+966512345678")] // valid, but not a number an Egyptian kiosk can use
    public async Task Kiosk_NeedsAnEgyptianMobile(string? mobile)
    {
        ConnectKashier();
        await Assert.ThrowsAsync<ConflictException>(() => PayAtKiosk(mobile));
        Assert.Empty(_kashier.KioskRequests);
    }

    [Fact]
    public async Task Kiosk_ReusesTheUnpaidCode_UntilItIsAboutToExpire()
    {
        ConnectKashier();
        _kashier.KioskExpiry = _clock.UtcNow.AddHours(2);
        var first = await PayAtKiosk();

        Assert.Equal(first.Reference, (await PayAtKiosk()).Reference);
        Assert.Single(_kashier.KioskRequests);
        var open = (await ServiceAs(Student()).GetPaymentOptionsAsync(null, null)).OpenKioskPayment;
        Assert.Equal("CODE1", open!.Code);
        // The warning is about THIS purchase only.
        Assert.Null((await ServiceAs(Student()).GetPaymentOptionsAsync(null, Guid.NewGuid())).OpenKioskPayment);

        _clock.UtcNow = _clock.UtcNow.AddMinutes(110);
        _kashier.KioskExpiry = _clock.UtcNow.AddHours(2);
        Assert.NotEqual(first.Reference, (await PayAtKiosk()).Reference);
    }

    [Fact]
    public async Task Kiosk_IssuesANewCode_WhenTheBalanceChanged()
    {
        ConnectKashier();
        _kashier.KioskExpiry = _clock.UtcNow.AddHours(24);
        await PayAtKiosk();
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId, StudentId = _studentA.Id, Amount = 200, PaymentDateUtc = _clock.UtcNow, PaymentMethod = "Cash"
        });
        _db.Context.SaveChanges();

        Assert.Equal(1000, (await PayAtKiosk()).Amount);
        Assert.Equal(2, _kashier.KioskRequests.Count);
    }

    public void Dispose() => _db.Dispose();
}
