using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Infrastructure.Execution;
using TeacherOS.Infrastructure.Payments;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Kashier webhooks, reconciliation and center onboarding against a real database context.</summary>
public class KashierPaymentTests : IDisposable
{
    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string Unprotect(string ciphertext) => ciphertext[4..];
    }

    /// <summary>The real adapter for signatures, a canned answer for the order lookup.</summary>
    private sealed class LookupGateway(IKashierGateway inner) : IKashierGateway
    {
        public GatewayCallbackResult? Found;
        public Task<GatewayCallbackResult?> FindCompletedPaymentAsync(string specialReference, PaymentGatewayCredentials credentials, CancellationToken ct = default) => Task.FromResult(Found);
        public string? ReadCallbackReference(string rawBody) => inner.ReadCallbackReference(rawBody);
        public GatewayCallbackResult? VerifyAndParseCallback(string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials) => inner.VerifyAndParseCallback(rawBody, receivedHmac, credentials);
        public Task<KioskCodeResult> CreateKioskCodeAsync(CreateKioskCodeRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RefundResult> RefundAsync(RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly PaymentIntent _intent;
    private readonly LookupGateway _gateway;
    private readonly KashierWebhookService _webhooks;
    private readonly KashierOptions _options = new() { Enabled = true, ServerIpAddress = "203.0.113.7" };

    public KashierPaymentTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var student = new Student { TenantId = _tenantId, FirstName = "Ali", LastName = "A", EnrollmentDateUtc = _clock.UtcNow };
        _intent = new PaymentIntent
        {
            TenantId = _tenantId, StudentId = student.Id, SpecialReference = "ref-1", Amount = 50m, IntendedAmountCents = 5000,
            Provider = PaymentProvider.Kashier, Environment = PaymentEnvironment.Test,
            Method = OnlinePaymentMethod.Kiosk, KioskCode = "778899", KioskCodeExpiresAtUtc = _clock.UtcNow.AddHours(24)
        };
        _db.Context.AddRange(student, _intent, new KashierAccount
        {
            TenantId = _tenantId, Environment = PaymentEnvironment.Test, IsEnabled = true, MerchantId = "MID-1-1",
            SecretKeyEncrypted = "enc:ksk_test_abc", ApiKeyEncrypted = "enc:" + KashierTestData.ApiKey, KioskEnabled = true
        });
        _db.Context.SaveChanges();

        _gateway = new LookupGateway(new KashierPaymentGateway(
            new HttpClient(), Options.Create(_options), _clock, NullLogger<KashierPaymentGateway>.Instance));
        _webhooks = new KashierWebhookService(
            _db.Context, _gateway,
            new TenantGatewayCredentialProvider(_db.Context, new FakeCurrentUser { TenantId = null }, new FakeSecretProtector()),
            new GatewayPaymentSettlement(_db.Context, new ExecutionContextOverride(), new FakeNotificationService(), _clock,
                NullLogger<GatewayPaymentSettlement>.Instance),
            _clock, NullLogger<KashierWebhookService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private Task<WebhookProcessResult> Receive(Dictionary<string, object> data, string eventName = "pay") =>
        _webhooks.ProcessCallbackAsync(KashierTestData.Body(data, eventName), KashierTestData.Sign(data));

    private List<PaymentTransaction> Transactions() =>
        _db.Context.PaymentTransactions.IgnoreQueryFilters().OrderByDescending(t => t.Amount).ToList();

    // --- Webhooks ---

    [Fact]
    public async Task KioskPayment_IsCreditedOnlyWhenPaid_AndOnlyOnce()
    {
        // The code being generated, then the cash arriving, under one transaction id.
        Assert.Equal(WebhookProcessResult.Pending, await Receive(KashierTestData.Data("ref-1", method: "basata"), "generate_code"));
        Assert.Empty(Transactions());

        var paid = KashierTestData.Data("ref-1", method: "basata");
        Assert.Equal(WebhookProcessResult.Credited, await Receive(paid));
        Assert.Equal(WebhookProcessResult.Duplicate, await Receive(paid));

        var tx = Assert.Single(Transactions());
        Assert.Equal(50m, tx.Amount);
        Assert.Equal("Kashier:basata", tx.PaymentMethod);
        Assert.Equal(PaymentIntentStatus.Paid, _intent.Status);
        Assert.Equal(OnlinePaymentMethod.Kiosk, _intent.Method);
    }

    [Fact]
    public async Task ExpiredIntent_IsStillCreditedByALateWebhook()
    {
        _intent.Status = PaymentIntentStatus.Expired;
        _db.Context.SaveChanges();
        Assert.Equal(WebhookProcessResult.Credited, await Receive(KashierTestData.Data("ref-1")));
    }

    [Fact]
    public async Task WrongSignature_Amount_OrReference_CreditsNothing()
    {
        var data = KashierTestData.Data("ref-1");
        Assert.Equal(WebhookProcessResult.SignatureInvalid, await _webhooks.ProcessCallbackAsync(KashierTestData.Body(data), new string('0', 64)));
        Assert.Equal(WebhookProcessResult.SignatureInvalid, await _webhooks.ProcessCallbackAsync(KashierTestData.Body(data), null));
        Assert.Equal(WebhookProcessResult.IntentNotFound, await Receive(KashierTestData.Data("someone-else")));
        Assert.Equal(WebhookProcessResult.Mismatch, await Receive(KashierTestData.Data("ref-1", amount: 1)));
        Assert.Empty(Transactions());
    }

    [Fact]
    public async Task PartialRefund_KeepsThePurchase_FullRefundUndoesIt()
    {
        await Receive(KashierTestData.Data("ref-1"));

        // Even if Kashier reuses the payment's transaction id, the refund is not a "duplicate" of it.
        Assert.Equal(WebhookProcessResult.Reversed, await Receive(KashierTestData.Data("ref-1", amount: 20), "partial_refund"));
        Assert.Equal(PaymentIntentStatus.Paid, _intent.Status);
        Assert.Equal(WebhookProcessResult.Reversed, await Receive(KashierTestData.Data("ref-1", amount: 30), "refund"));
        Assert.Equal(PaymentIntentStatus.Refunded, _intent.Status);
        Assert.Equal([50m, -20m, -30m], Transactions().Select(t => t.Amount));
    }

    // --- Reconciliation: the webhook never came ---

    [Fact]
    public async Task Reconcile_CreditsAPaymentWhoseWebhookWasLost()
    {
        _gateway.Found = KashierCallback.FindCompletedPayment(
            """{"data":[{"merchantOrderId":"ref-1","status":"CAPTURED","transactions":[{"operation":"pay","status":"SUCCESS","transactionId":"TX-1","amount":50,"currency":"EGP"}]}]}""", "ref-1");

        await _webhooks.ReconcileAsync(_intent.Id);
        Assert.Single(Transactions());
        // ...and the webhook turning up afterwards changes nothing.
        Assert.Equal(WebhookProcessResult.Duplicate, await Receive(KashierTestData.Data("ref-1")));
        Assert.Single(Transactions());
    }

    [Fact]
    public async Task Reconcile_ExpiresAKioskCode_OnlyLongAfterItLapsed()
    {
        _clock.UtcNow = _intent.KioskCodeExpiresAtUtc!.Value.AddHours(71);
        await _webhooks.ReconcileAsync(_intent.Id);
        Assert.Equal(PaymentIntentStatus.Pending, _intent.Status);
        Assert.Equal(_clock.UtcNow, _intent.LastInquiryAtUtc);

        _clock.UtcNow = _clock.UtcNow.AddHours(2);
        await _webhooks.ReconcileAsync(_intent.Id);
        Assert.Equal(PaymentIntentStatus.Expired, _intent.Status);
    }

    // --- Onboarding ---

    private KashierConfigService Settings(Guid? tenantId = null) => new(
        _db.Repo<KashierAccount>(), _db.Repo<PaymentIntent>(), new FakeCurrentUser { TenantId = tenantId ?? _tenantId },
        new FakeSecretProtector(), _db.UnitOfWork, _clock, Options.Create(_options), new SaveKashierSettingsRequestValidator());

    private static SaveKashierSettingsRequest Save(
        PaymentEnvironment environment = PaymentEnvironment.Live, string merchant = "MID-2-2",
        string? secret = "ksk_live_secret9876", string? api = "api-key-5432", bool card = true, bool kiosk = false) =>
        new(environment, merchant, secret, api, card, false, kiosk);

    [Fact]
    public async Task Save_EncryptsKeys_AndNeverReturnsThem()
    {
        var dto = await Settings().SaveAsync(Save());

        Assert.Equal("203.0.113.7", dto.ServerIpAddress);
        var live = dto.Accounts.Single(a => a.Environment == PaymentEnvironment.Live);
        Assert.True(live.Configured);
        Assert.Equal("9876", live.SecretKeyLast4);
        Assert.Equal("5432", live.ApiKeyLast4);
        Assert.DoesNotContain("ksk_live_secret", System.Text.Json.JsonSerializer.Serialize(dto));
        var row = _db.Context.KashierAccounts.Single(a => a.Environment == PaymentEnvironment.Live);
        Assert.Equal("enc:ksk_live_secret9876", row.SecretKeyEncrypted);
        Assert.Equal("enc:api-key-5432", row.ApiKeyEncrypted);
    }

    [Fact]
    public async Task Save_BlankKeys_KeepTheStoredOnes_ForTheSameMerchantOnly()
    {
        await Settings().SaveAsync(Save());
        var dto = await Settings().SaveAsync(Save(secret: "", api: null, kiosk: true));
        Assert.True(dto.Accounts.Single(a => a.Environment == PaymentEnvironment.Live).KioskEnabled);
        Assert.Equal("9876", dto.Accounts.Single(a => a.Environment == PaymentEnvironment.Live).SecretKeyLast4);

        await Assert.ThrowsAsync<ConflictException>(() => Settings().SaveAsync(Save(merchant: "MID-3-3", secret: null, api: null)));
    }

    [Fact]
    public async Task Save_RejectsBadInput()
    {
        await Assert.ThrowsAsync<ConflictException>(() => Settings().SaveAsync(Save(secret: "ksk_test_x"))); // test key as live
        await Assert.ThrowsAsync<ValidationException>(() => Settings().SaveAsync(Save(merchant: "12345")));
        await Assert.ThrowsAsync<ValidationException>(() => Settings().SaveAsync(Save(card: false)));

        _options.Enabled = false;
        await Assert.ThrowsAsync<ConflictException>(() => Settings().SaveAsync(Save()));
    }

    [Fact]
    public async Task Clear_WaitsForKioskCodesThatCanStillBePaid()
    {
        await Assert.ThrowsAsync<ConflictException>(() => Settings().ClearAsync(PaymentEnvironment.Test));

        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        await Settings().ClearAsync(PaymentEnvironment.Test);
        Assert.Null(_db.Context.KashierAccounts.Single().ApiKeyEncrypted);
    }
}
