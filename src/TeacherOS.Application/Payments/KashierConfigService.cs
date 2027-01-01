using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Application.Payments;

/// <summary>Masked view of one environment's Kashier config — NEVER carries a raw key.</summary>
public sealed record KashierAccountStatusDto(
    PaymentEnvironment Environment,
    bool Configured,
    bool IsEnabled,
    string? MerchantId,
    string? SecretKeyLast4,
    string? ApiKeyLast4,
    bool CardEnabled,
    bool WalletEnabled,
    bool KioskEnabled);

/// <param name="Available">False while Kashier is switched off for the whole platform.</param>
/// <param name="ServerIpAddress">The address the center must add to its secret key's allow-list.</param>
public sealed record KashierSettingsDto(
    bool Available, string? ServerIpAddress, IReadOnlyList<KashierAccountStatusDto> Accounts);

/// <summary>Save one environment's Kashier account. The two keys may be left blank once saved — the
/// stored ones are kept — so switching a payment method on or off needs no key re-entry.</summary>
public sealed record SaveKashierSettingsRequest(
    PaymentEnvironment Environment,
    string MerchantId,
    string? SecretKey,
    string? ApiKey,
    bool CardEnabled,
    bool WalletEnabled,
    bool KioskEnabled);

/// <summary>Per-center Kashier onboarding (Teacher/CenterAdmin). Same rules as
/// <see cref="IPaymobConfigService"/>: keys are encrypted at rest and reads are always masked.</summary>
public interface IKashierConfigService
{
    Task<KashierSettingsDto> GetStatusAsync(CancellationToken ct = default);
    Task<KashierSettingsDto> SaveAsync(SaveKashierSettingsRequest request, CancellationToken ct = default);
    Task ClearAsync(PaymentEnvironment environment, CancellationToken ct = default);
}

public sealed class KashierConfigService(
    IRepository<KashierAccount> accounts,
    IRepository<PaymentIntent> intents,
    ICurrentUser currentUser,
    ISecretProtector secretProtector,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<KashierOptions> options,
    IValidator<SaveKashierSettingsRequest> validator) : IKashierConfigService
{
    public async Task<KashierSettingsDto> GetStatusAsync(CancellationToken ct = default)
    {
        RequireTenant();
        var rows = await accounts.Query().OrderBy(a => a.Environment).ToListAsync(ct);
        var ip = options.Value.ServerIpAddress.Trim();
        return new KashierSettingsDto(options.Value.Enabled, ip.Length == 0 ? null : ip, rows.Select(ToStatus).ToList());
    }

    public async Task<KashierSettingsDto> SaveAsync(SaveKashierSettingsRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        var tenantId = RequireTenant();
        if (!options.Value.Enabled)
            throw new ConflictException(ValidationMessages.L(
                "Kashier is not switched on for this platform yet.", "خدمة كاشير غير مفعّلة على المنصة بعد."));

        var merchantId = request.MerchantId.Trim();
        var secretKey = NullIfBlank(request.SecretKey);
        var apiKey = NullIfBlank(request.ApiKey);
        RequireMatchingEnvironment(secretKey, request.Environment);

        var account = await accounts.Query().FirstOrDefaultAsync(a => a.Environment == request.Environment, ct);

        // Blank keys mean "keep the stored ones" — which only makes sense for the same merchant.
        var sameMerchant = string.Equals(account?.MerchantId, merchantId, StringComparison.OrdinalIgnoreCase);
        if ((secretKey is null && (!sameMerchant || account?.SecretKeyEncrypted is null))
            || (apiKey is null && (!sameMerchant || account?.ApiKeyEncrypted is null)))
            throw new ConflictException(ValidationMessages.L(
                "Enter both the secret key and the Payment API key for this merchant ID.",
                "أدخل المفتاح السري ومفتاح Payment API الخاصين بمعرّف التاجر هذا."));

        if (account?.MerchantId is not null && !sameMerchant)
            await EnsureNoUnpaidCodesAsync(request.Environment, ct);

        if (account is null)
        {
            account = new KashierAccount { TenantId = tenantId, Environment = request.Environment };
            await accounts.AddAsync(account, ct);
        }

        account.MerchantId = merchantId;
        if (secretKey is not null)
        {
            account.SecretKeyEncrypted = secretProtector.Protect(secretKey);
            account.SecretKeyLast4 = Last4(secretKey);
        }
        if (apiKey is not null)
        {
            account.ApiKeyEncrypted = secretProtector.Protect(apiKey);
            account.ApiKeyLast4 = Last4(apiKey);
        }
        account.CardEnabled = request.CardEnabled;
        account.WalletEnabled = request.WalletEnabled;
        account.KioskEnabled = request.KioskEnabled;
        account.IsEnabled = true;

        await unitOfWork.SaveChangesAsync(ct);
        return await GetStatusAsync(ct);
    }

    public async Task ClearAsync(PaymentEnvironment environment, CancellationToken ct = default)
    {
        RequireTenant();
        var account = await accounts.Query().FirstOrDefaultAsync(a => a.Environment == environment, ct);
        if (account is null) return;
        await EnsureNoUnpaidCodesAsync(environment, ct);

        account.MerchantId = null;
        account.SecretKeyEncrypted = null;
        account.ApiKeyEncrypted = null;
        account.SecretKeyLast4 = null;
        account.ApiKeyLast4 = null;
        account.CardEnabled = false;
        account.WalletEnabled = false;
        account.KioskEnabled = false;
        account.IsEnabled = false;
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>A kiosk code outlives the page it was shown on. Once this account's keys are gone its
    /// webhook can no longer be verified, so cash handed over at the kiosk would never be credited.</summary>
    private async Task EnsureNoUnpaidCodesAsync(PaymentEnvironment environment, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var open = await intents.Query().CountAsync(i =>
            i.Provider == PaymentProvider.Kashier && i.Environment == environment
            && i.Status == PaymentIntentStatus.Pending && i.KioskCodeExpiresAtUtc > now, ct);
        if (open > 0)
            throw new ConflictException(ValidationMessages.L(
                $"{open} kiosk payment code(s) can still be paid through this account. Turn off kiosk payments first, then remove the account once the codes expire.",
                $"يوجد {open} من أكواد الدفع التي ما زال يمكن سدادها عبر هذا الحساب. أوقف الدفع في المنافذ أولًا، ثم أزل الحساب بعد انتهاء صلاحية الأكواد."));
    }

    /// <summary>New Kashier secret keys name their mode (ksk_test_ / ksk_live_). Keys issued before
    /// that format carry no hint, so they are accepted as they are.</summary>
    private static void RequireMatchingEnvironment(string? secretKey, PaymentEnvironment environment)
    {
        if (secretKey is null || !secretKey.StartsWith("ksk_", StringComparison.Ordinal)) return;
        var expected = environment == PaymentEnvironment.Live ? "ksk_live_" : "ksk_test_";
        if (!secretKey.StartsWith(expected, StringComparison.Ordinal))
            throw new ConflictException(ValidationMessages.L(
                $"The secret key doesn't match the {environment} environment (expected a key starting with '{expected}').",
                $"المفتاح السري لا يطابق بيئة {environment} (يجب أن يبدأ بـ '{expected}')."));
    }

    private static KashierAccountStatusDto ToStatus(KashierAccount a) => new(
        a.Environment,
        Configured: a.SecretKeyEncrypted != null && a.ApiKeyEncrypted != null && a.MerchantId != null,
        a.IsEnabled,
        a.MerchantId,
        a.SecretKeyLast4,
        a.ApiKeyLast4,
        a.CardEnabled,
        a.WalletEnabled,
        a.KioskEnabled);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Last4(string value) => value.Length <= 4 ? value : value[^4..];

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
}

public sealed class SaveKashierSettingsRequestValidator : AbstractValidator<SaveKashierSettingsRequest>
{
    public SaveKashierSettingsRequestValidator()
    {
        RuleFor(x => x.MerchantId).NotEmpty().MaximumLength(100)
            .Must(v => v.Trim().StartsWith("MID-", StringComparison.OrdinalIgnoreCase))
            .WithMessage(_ => ValidationMessages.L(
                "The merchant ID should start with 'MID-'.", "معرّف التاجر يجب أن يبدأ بـ 'MID-'."));
        RuleFor(x => x.SecretKey).MaximumLength(300);
        RuleFor(x => x.ApiKey).MaximumLength(300);
        RuleFor(x => x)
            .Must(x => x.CardEnabled || x.WalletEnabled || x.KioskEnabled)
            .WithMessage(_ => ValidationMessages.L(
                "Turn on at least one payment method (card, wallet, or kiosk).",
                "فعّل وسيلة دفع واحدة على الأقل (بطاقة، محفظة، أو منفذ دفع)."));
    }
}
