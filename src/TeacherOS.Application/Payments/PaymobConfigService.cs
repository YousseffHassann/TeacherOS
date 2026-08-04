using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Application.Payments;

/// <summary>Masked view of one environment's Paymob config — NEVER carries a raw secret.</summary>
public sealed record PaymobAccountStatusDto(
    PaymentEnvironment Environment,
    bool Configured,
    bool IsEnabled,
    string? PublicKey,
    string? SecretKeyLast4,
    string? HmacSecretLast4,
    int? CardIntegrationId,
    int? WalletIntegrationId,
    int? InstaPayIntegrationId,
    int? MeezaIntegrationId,
    Guid? WebhookRouteToken,
    DateTime? LastValidatedAtUtc,
    string? LastValidationResult);

public sealed record PaymobSettingsDto(IReadOnlyList<PaymobAccountStatusDto> Accounts);

/// <summary>Save/replace one environment's Paymob credentials for the current center.</summary>
public sealed record SavePaymobSettingsRequest(
    PaymentEnvironment Environment,
    string PublicKey,
    string SecretKey,
    string HmacSecret,
    int? CardIntegrationId,
    int? WalletIntegrationId,
    int? InstaPayIntegrationId,
    int? MeezaIntegrationId);

/// <summary>
/// Per-center Paymob onboarding (Teacher/CenterAdmin), mirroring <c>IWhatsAppSettingsService</c>
/// but storing the secret and HMAC keys ENCRYPTED at rest via <see cref="ISecretProtector"/>.
/// Reads are always masked (last-4 only); a raw secret never leaves the service.
/// Phase A validates key format/environment agreement; a live Paymob probe is added with the
/// gateway adapter (Phase B). See docs/payments-online-integration.md.
/// </summary>
public interface IPaymobConfigService
{
    Task<PaymobSettingsDto> GetStatusAsync(CancellationToken ct = default);
    Task<PaymobSettingsDto> SaveAsync(SavePaymobSettingsRequest request, CancellationToken ct = default);
    Task ClearAsync(PaymentEnvironment environment, CancellationToken ct = default);
    /// <summary>Whether the current center has at least one enabled, fully-configured account.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct = default);
}

public sealed class PaymobConfigService(
    IRepository<PaymobAccount> accounts,
    ICurrentUser currentUser,
    ISecretProtector secretProtector,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<SavePaymobSettingsRequest> validator) : IPaymobConfigService
{
    public async Task<PaymobSettingsDto> GetStatusAsync(CancellationToken ct = default)
    {
        RequireTenant();
        var rows = await accounts.Query()
            .OrderBy(a => a.Environment)
            .ToListAsync(ct);
        return new PaymobSettingsDto(rows.Select(ToStatus).ToList());
    }

    public async Task<PaymobSettingsDto> SaveAsync(SavePaymobSettingsRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        var tenantId = RequireTenant();

        var publicKey = request.PublicKey.Trim();
        var secretKey = request.SecretKey.Trim();
        var hmacSecret = request.HmacSecret.Trim();

        // Environment/key-prefix agreement — Paymob keys are environment-specific, and a test key
        // mixed with a live integration id is the #1 onboarding failure (a 404 at checkout).
        var expected = request.Environment == PaymentEnvironment.Live ? "_live_" : "_test_";
        if (!secretKey.Contains(expected, StringComparison.Ordinal) || !publicKey.Contains(expected, StringComparison.Ordinal))
            throw new ConflictException(ValidationMessages.L(
                $"The keys don't match the {request.Environment} environment (expected keys containing '{expected}').",
                $"المفاتيح لا تطابق بيئة {request.Environment} (يجب أن تحتوي على '{expected}')."));

        var account = await accounts.Query()
            .FirstOrDefaultAsync(a => a.Environment == request.Environment && a.Provider == PaymentProvider.Paymob, ct);
        if (account is null)
        {
            account = new PaymobAccount
            {
                TenantId = tenantId,
                Provider = PaymentProvider.Paymob,
                Environment = request.Environment,
                WebhookRouteToken = Guid.NewGuid()
            };
            await accounts.AddAsync(account, ct);
        }

        account.PublicKey = publicKey;
        account.SecretKeyEncrypted = secretProtector.Protect(secretKey);
        account.HmacSecretEncrypted = secretProtector.Protect(hmacSecret);
        account.SecretKeyLast4 = Last4(secretKey);
        account.HmacSecretLast4 = Last4(hmacSecret);
        account.CardIntegrationId = request.CardIntegrationId;
        account.WalletIntegrationId = request.WalletIntegrationId;
        account.InstaPayIntegrationId = request.InstaPayIntegrationId;
        account.MeezaIntegrationId = request.MeezaIntegrationId;
        account.IsEnabled = true;
        account.LastValidatedAtUtc = clock.UtcNow;
        account.LastValidationResult = "FormatValidated";

        await unitOfWork.SaveChangesAsync(ct);
        return await GetStatusAsync(ct);
    }

    public async Task ClearAsync(PaymentEnvironment environment, CancellationToken ct = default)
    {
        RequireTenant();
        var account = await accounts.Query()
            .FirstOrDefaultAsync(a => a.Environment == environment && a.Provider == PaymentProvider.Paymob, ct);
        if (account is null) return;

        // Clear the secrets and disable, keeping the row (mirrors WhatsApp ClearAsync).
        account.PublicKey = null;
        account.SecretKeyEncrypted = null;
        account.HmacSecretEncrypted = null;
        account.PreviousHmacSecretEncrypted = null;
        account.PreviousHmacValidUntilUtc = null;
        account.SecretKeyLast4 = null;
        account.HmacSecretLast4 = null;
        account.CardIntegrationId = null;
        account.WalletIntegrationId = null;
        account.InstaPayIntegrationId = null;
        account.MeezaIntegrationId = null;
        account.IsEnabled = false;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default)
    {
        if (currentUser.TenantId is null) return false;
        return await accounts.Query().AnyAsync(a =>
            a.IsEnabled
            && a.SecretKeyEncrypted != null
            && a.HmacSecretEncrypted != null
            && a.PublicKey != null, ct);
    }

    private static PaymobAccountStatusDto ToStatus(PaymobAccount a) => new(
        a.Environment,
        Configured: a.SecretKeyEncrypted != null && a.HmacSecretEncrypted != null && a.PublicKey != null,
        a.IsEnabled,
        a.PublicKey,
        a.SecretKeyLast4,
        a.HmacSecretLast4,
        a.CardIntegrationId,
        a.WalletIntegrationId,
        a.InstaPayIntegrationId,
        a.MeezaIntegrationId,
        a.WebhookRouteToken,
        a.LastValidatedAtUtc,
        a.LastValidationResult);

    private static string Last4(string value) =>
        value.Length <= 4 ? value : value[^4..];

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
}

public sealed class SavePaymobSettingsRequestValidator : AbstractValidator<SavePaymobSettingsRequest>
{
    public SavePaymobSettingsRequestValidator()
    {
        RuleFor(x => x.PublicKey).NotEmpty().MaximumLength(200)
            .Must(v => v.Trim().StartsWith("egy_pk_", StringComparison.Ordinal))
            .WithMessage(_ => ValidationMessages.L(
                "The public key should start with 'egy_pk_'.", "المفتاح العام يجب أن يبدأ بـ 'egy_pk_'."));
        RuleFor(x => x.SecretKey).NotEmpty().MaximumLength(200)
            .Must(v => v.Trim().StartsWith("egy_sk_", StringComparison.Ordinal))
            .WithMessage(_ => ValidationMessages.L(
                "The secret key should start with 'egy_sk_'.", "المفتاح السري يجب أن يبدأ بـ 'egy_sk_'."));
        RuleFor(x => x.HmacSecret).NotEmpty().MaximumLength(200);
        RuleFor(x => x)
            .Must(x => x.CardIntegrationId is > 0 || x.WalletIntegrationId is > 0
                       || x.InstaPayIntegrationId is > 0 || x.MeezaIntegrationId is > 0)
            .WithMessage(_ => ValidationMessages.L(
                "Provide at least one integration id (card, wallet, InstaPay, or Meeza).",
                "أدخل معرّف تكامل واحدًا على الأقل (بطاقة، محفظة، إنستاباي، أو ميزة)."));
    }
}
