using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Infrastructure.Execution;
using TeacherOS.Infrastructure.Payments;
using Xunit;

namespace TeacherOS.UnitTests;

public class PaymobWebhookServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly PaymentIntent _intent;
    private readonly FakeNotificationService _notifications = new();
    private readonly PaymobWebhookService _service;

    private sealed class FakeCredentialProvider(PaymentGatewayCredentials creds) : IPaymentGatewayCredentialProvider
    {
        public Task<PaymentGatewayCredentials?> GetForCurrentTenantAsync(PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default)
            => Task.FromResult<PaymentGatewayCredentials?>(creds);
        public Task<PaymentGatewayCredentials?> GetForTenantAsync(Guid tenantId, PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default)
            => Task.FromResult<PaymentGatewayCredentials?>(creds);
    }

    public PaymobWebhookServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var student = new Student { TenantId = _tenantId, FirstName = "Ali", LastName = "A", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Add(student);
        _intent = new PaymentIntent
        {
            TenantId = _tenantId,
            StudentId = student.Id,
            SpecialReference = "ref-1",
            GatewayOrderId = "987654321",
            Amount = 50m,
            IntendedAmountCents = 5000,
            CurrencyCode = "EGP",
            Status = PaymentIntentStatus.Pending,
            Environment = PaymentEnvironment.Test
        };
        _db.Context.Add(_intent);
        _db.Context.SaveChanges();

        var creds = new PaymentGatewayCredentials(
            PaymentProvider.Paymob, PaymentEnvironment.Test,
            SecretKey: "egy_sk_test_x", PublicKey: "egy_pk_test_x",
            HmacSecret: PaymobTestData.HmacSecret, PreviousHmacSecret: null, PreviousHmacValidUntilUtc: null,
            IntegrationIds: [100200], ApiKey: null);

        var gateway = new PaymobPaymentGateway(new HttpClient(), Options.Create(new PaymobOptions()));
        _service = new PaymobWebhookService(
            _db.Context, gateway, new FakeCredentialProvider(creds),
            new GatewayPaymentSettlement(
                _db.Context, new ExecutionContextOverride(), _notifications, _clock,
                NullLogger<GatewayPaymentSettlement>.Instance),
            NullLogger<PaymobWebhookService>.Instance);
    }

    private PaymobTestData.Fields Success(long id = 123456789) =>
        new(Id: id, OrderId: 987654321, MerchantOrderId: "ref-1");

    private Task<WebhookProcessResult> Process(PaymobTestData.Fields f, string? hmac = null) =>
        _service.ProcessProcessedCallbackAsync(PaymobTestData.Json(f), hmac ?? PaymobTestData.Hmac(f));

    private int TransactionCount() => _db.Context.PaymentTransactions.IgnoreQueryFilters().Count();

    [Fact]
    public async Task ValidSuccess_CreditsExactlyOnce()
    {
        var result = await Process(Success());

        Assert.Equal(WebhookProcessResult.Credited, result);
        var tx = Assert.Single(_db.Context.PaymentTransactions.IgnoreQueryFilters().ToList());
        Assert.Equal(50m, tx.Amount);
        Assert.Equal("123456789", tx.GatewayTransactionId);
        Assert.Equal(_intent.Id, tx.PaymentIntentId);
        Assert.Equal(PaymentIntentStatus.Paid, _intent.Status);
        // A receipt is sent to the family on a cleared payment.
        Assert.Contains(_notifications.Receipts, r => r.StudentId == _intent.StudentId && r.Amount == 50m);
    }

    [Fact]
    public async Task DuplicateDelivery_DoesNotDoubleCredit()
    {
        Assert.Equal(WebhookProcessResult.Credited, await Process(Success()));
        Assert.Equal(WebhookProcessResult.Duplicate, await Process(Success()));
        Assert.Equal(1, TransactionCount());
    }

    [Fact]
    public async Task SecondDistinctTxnForPaidIntent_DoesNotDoubleCredit()
    {
        // Auth+capture / retried delivery arrives with a DIFFERENT obj.id for the same order.
        await Process(Success(id: 111));
        var result = await Process(Success(id: 222));

        Assert.Equal(WebhookProcessResult.Duplicate, result);
        Assert.Equal(1, TransactionCount());
    }

    [Fact]
    public async Task TamperedSignature_RejectedAndNothingCredited()
    {
        var f = Success();
        var badHmac = PaymobTestData.Hmac(f)[..60] + "0000";

        var result = await Process(f, badHmac);

        Assert.Equal(WebhookProcessResult.SignatureInvalid, result);
        Assert.Equal(0, TransactionCount());
        Assert.Equal(PaymentIntentStatus.Pending, _intent.Status);
    }

    [Fact]
    public async Task AmountMismatch_NotCredited()
    {
        var f = Success() with { AmountCents = 9999 };

        var result = await Process(f);

        Assert.Equal(WebhookProcessResult.Mismatch, result);
        Assert.Equal(0, TransactionCount());
        Assert.Equal(PaymentEventOutcome.AmountMismatch,
            _db.Context.PaymentGatewayEvents.IgnoreQueryFilters().Single().Outcome);
    }

    [Fact]
    public async Task OrderIdMismatch_NotCredited()
    {
        // Valid signature, but the SIGNED order.id doesn't match the stored intent (retargeting).
        var f = Success() with { OrderId = 555555 };

        var result = await Process(f);

        Assert.Equal(WebhookProcessResult.Mismatch, result);
        Assert.Equal(0, TransactionCount());
    }

    [Fact]
    public async Task WrongIntegrationId_NotCredited()
    {
        var f = Success() with { IntegrationId = 999999 };

        Assert.Equal(WebhookProcessResult.Mismatch, await Process(f));
        Assert.Equal(0, TransactionCount());
    }

    [Fact]
    public async Task PendingCallback_NotCredited()
    {
        Assert.Equal(WebhookProcessResult.Pending, await Process(Success() with { Pending = true }));
        Assert.Equal(0, TransactionCount());
    }

    [Fact]
    public async Task PendingThenPaid_UnderTheSameTransactionId_IsCreditedOnce()
    {
        // Wallets report "pending" first and "paid" later with the SAME obj.id.
        Assert.Equal(WebhookProcessResult.Pending, await Process(Success() with { Pending = true, Success = false }));
        Assert.Equal(WebhookProcessResult.Credited, await Process(Success()));
        Assert.Equal(WebhookProcessResult.Duplicate, await Process(Success()));

        Assert.Equal(1, TransactionCount());
        Assert.Equal(PaymentEventOutcome.Credited,
            _db.Context.PaymentGatewayEvents.IgnoreQueryFilters().Single().Outcome);
    }

    [Fact]
    public async Task DeclinedRefund_MovesNoMoney()
    {
        await Process(Success(id: 111));

        var result = await Process(Success(id: 222) with { IsRefunded = true, Success = false });

        Assert.Equal(WebhookProcessResult.Failed, result);
        Assert.Equal(1, TransactionCount());
        Assert.Equal(PaymentIntentStatus.Paid, _intent.Status);
    }

    [Fact]
    public async Task VoidOfSomethingNeverCredited_DoesNotChargeTheStudent()
    {
        Assert.Equal(WebhookProcessResult.Mismatch, await Process(Success() with { IsVoided = true }));
        Assert.Equal(0, TransactionCount());
    }

    [Fact]
    public async Task AuthOnlyWithoutCapture_NotCredited()
    {
        var f = Success() with { IsAuth = true, IsCapture = false, IsStandalone = false };

        Assert.Equal(WebhookProcessResult.Pending, await Process(f));
        Assert.Equal(0, TransactionCount());
    }

    [Fact]
    public async Task RefundCallback_RecordsCompensatingReversal()
    {
        await Process(Success(id: 111));                 // credit first
        var refund = Success(id: 222) with { IsRefunded = true, HasParentTransaction = true };

        var result = await Process(refund);

        Assert.Equal(WebhookProcessResult.Reversed, result);
        Assert.Equal(PaymentIntentStatus.Refunded, _intent.Status);
        var rows = _db.Context.PaymentTransactions.IgnoreQueryFilters().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.Amount == 50m);     // the credit
        Assert.Contains(rows, r => r.Amount == -50m);    // the reversal
    }

    /// <summary>Puts the intent on a lesson sold with a 30-day window.</summary>
    private TeacherOS.Domain.Lessons.Lesson SellLesson()
    {
        var lesson = new TeacherOS.Domain.Lessons.Lesson
        {
            TenantId = _tenantId, CourseId = Guid.NewGuid(), Title = "Optics", IsPublished = true,
            AccessMode = TeacherOS.Domain.Lessons.LessonAccessMode.PurchaseOnly, Price = 50m, AccessDays = 30
        };
        _db.Context.Add(lesson);
        _intent.LessonId = lesson.Id;
        _db.Context.SaveChanges();
        return lesson;
    }

    [Fact]
    public async Task LessonPurchase_EnrollsTheStudent_AsLessonRevenue()
    {
        var lesson = SellLesson();

        Assert.Equal(WebhookProcessResult.Credited, await Process(Success()));

        var tx = Assert.Single(_db.Context.PaymentTransactions.IgnoreQueryFilters().ToList());
        Assert.Equal(lesson.Id, tx.LessonId); // kept out of tuition balances
        var enrollment = Assert.Single(_db.Context.LessonEnrollments.ToList());
        Assert.Equal(_intent.StudentId, enrollment.StudentId);
        Assert.Equal(TeacherOS.Domain.Lessons.LessonEnrollmentSource.Online, enrollment.Source);
        Assert.Equal(tx.Id, enrollment.PaymentTransactionId);
        Assert.Equal(_clock.UtcNow.AddDays(30), enrollment.ExpiresAtUtc);
    }

    [Fact]
    public async Task LessonRefund_ClosesTheLessonAgain()
    {
        SellLesson();
        await Process(Success(id: 111));

        await Process(Success(id: 222) with { IsRefunded = true, HasParentTransaction = true });

        Assert.NotNull(Assert.Single(_db.Context.LessonEnrollments.ToList()).RevokedAtUtc);
    }

    public void Dispose() => _db.Dispose();
}
