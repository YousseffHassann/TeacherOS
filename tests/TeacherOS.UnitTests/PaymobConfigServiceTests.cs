using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using Xunit;

namespace TeacherOS.UnitTests;

public class PaymobConfigServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly PaymobConfigService _service;

    // Reversible stand-in so the test asserts "stored value is transformed, not plaintext"
    // without depending on Data Protection (that is covered separately).
    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string Unprotect(string ciphertext) => ciphertext.StartsWith("enc:", StringComparison.Ordinal)
            ? ciphertext[4..]
            : throw new System.Security.Cryptography.CryptographicException("bad ciphertext");
    }

    public PaymobConfigServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _service = new PaymobConfigService(
            _db.Repo<PaymobAccount>(),
            new FakeCurrentUser { TenantId = _tenantId },
            new FakeSecretProtector(),
            _db.UnitOfWork,
            _clock,
            new SavePaymobSettingsRequestValidator());
    }

    private static SavePaymobSettingsRequest TestKeys(PaymentEnvironment env = PaymentEnvironment.Test) =>
        new(env,
            PublicKey: $"egy_pk_{env.ToString().ToLowerInvariant()}_abcd1234",
            SecretKey: $"egy_sk_{env.ToString().ToLowerInvariant()}_wxyz5678",
            HmacSecret: "hmac-secret-value",
            CardIntegrationId: 100200, WalletIntegrationId: 100201,
            InstaPayIntegrationId: null, MeezaIntegrationId: null);

    [Fact]
    public async Task Save_EncryptsSecretsAtRest_AndReturnsMaskedStatus()
    {
        var dto = await _service.SaveAsync(TestKeys());

        var status = Assert.Single(dto.Accounts);
        Assert.True(status.Configured);
        Assert.True(status.IsEnabled);
        Assert.Equal("egy_pk_test_abcd1234", status.PublicKey);
        Assert.Equal("5678", status.SecretKeyLast4);   // last 4 of the secret key
        Assert.Equal(100200, status.CardIntegrationId);

        // Persisted secret goes through the protector, not stored raw. (Real ciphertext opacity
        // + tamper-detection is covered by DataProtectionSecretProtectorTests.)
        var account = await _db.Context.PaymobAccounts.AsNoTracking().SingleAsync();
        Assert.Equal("enc:egy_sk_test_wxyz5678", account.SecretKeyEncrypted);
        Assert.Equal("enc:hmac-secret-value", account.HmacSecretEncrypted);
    }

    [Fact]
    public async Task Save_KeysNotMatchingEnvironment_Throws()
    {
        // Live keys declared under the Test environment must be rejected.
        var mismatched = new SavePaymobSettingsRequest(
            PaymentEnvironment.Test,
            PublicKey: "egy_pk_live_abcd1234",
            SecretKey: "egy_sk_live_wxyz5678",
            HmacSecret: "hmac",
            CardIntegrationId: 1, WalletIntegrationId: null, InstaPayIntegrationId: null, MeezaIntegrationId: null);

        await Assert.ThrowsAsync<ConflictException>(() => _service.SaveAsync(mismatched));
    }

    [Fact]
    public async Task Save_InvalidPublicKeyPrefix_FailsValidation()
    {
        var bad = TestKeys() with { PublicKey = "not-a-paymob-key" };
        await Assert.ThrowsAsync<ValidationException>(() => _service.SaveAsync(bad));
    }

    [Fact]
    public async Task Save_NoIntegrationId_FailsValidation()
    {
        var bad = TestKeys() with { CardIntegrationId = null, WalletIntegrationId = null };
        await Assert.ThrowsAsync<ValidationException>(() => _service.SaveAsync(bad));
    }

    [Fact]
    public async Task IsConfigured_TrueAfterSave_FalseAfterClear()
    {
        var options = new OnlinePaymentOptions(
            _db.Repo<PaymobAccount>(), _db.Repo<KashierAccount>(), new FakeCurrentUser { TenantId = _tenantId },
            Microsoft.Extensions.Options.Options.Create(new KashierOptions()));
        Assert.False(await options.IsConfiguredAsync());

        await _service.SaveAsync(TestKeys());
        Assert.True(await options.IsConfiguredAsync());

        await _service.ClearAsync(PaymentEnvironment.Test);
        Assert.False(await options.IsConfiguredAsync());

        var account = await _db.Context.PaymobAccounts.AsNoTracking().SingleAsync();
        Assert.False(account.IsEnabled);
        Assert.Null(account.SecretKeyEncrypted);
        Assert.Null(account.HmacSecretEncrypted);
        Assert.Null(account.SecretKeyLast4);
    }

    [Fact]
    public async Task Save_Twice_UpsertsSameEnvironmentRow()
    {
        await _service.SaveAsync(TestKeys());
        await _service.SaveAsync(TestKeys() with { CardIntegrationId = 999 });

        var account = await _db.Context.PaymobAccounts.AsNoTracking().SingleAsync(); // still one row
        Assert.Equal(999, account.CardIntegrationId);
    }

    public void Dispose() => _db.Dispose();
}
