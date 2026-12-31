using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Resolves a tenant's merchant account (<see cref="PaymobAccount"/> or <see cref="KashierAccount"/>)
/// and decrypts its secrets into transient <see cref="PaymentGatewayCredentials"/>. The webhook path
/// (<see cref="GetForTenantAsync"/>) bypasses the global tenant filter because the anonymous callback
/// carries no principal — but it always filters by the explicit tenant id resolved from the stored
/// intent, never trusting the callback. Returns null when no enabled, fully-configured account exists.
/// </summary>
public sealed class TenantGatewayCredentialProvider(
    AppDbContext db,
    ICurrentUser currentUser,
    ISecretProtector secretProtector) : IPaymentGatewayCredentialProvider
{
    public async Task<PaymentGatewayCredentials?> GetForCurrentTenantAsync(
        PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default) =>
        currentUser.TenantId is { } tenantId
            ? await GetForTenantAsync(tenantId, provider, environment, ct)
            : null;

    public async Task<PaymentGatewayCredentials?> GetForTenantAsync(
        Guid tenantId, PaymentProvider provider, PaymentEnvironment environment, CancellationToken ct = default) =>
        provider switch
        {
            PaymentProvider.Paymob => Map(await db.PaymobAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a =>
                    a.TenantId == tenantId && a.Environment == environment && a.Provider == PaymentProvider.Paymob, ct)),
            PaymentProvider.Kashier => Map(await db.KashierAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Environment == environment, ct)),
            _ => null
        };

    private PaymentGatewayCredentials? Map(PaymobAccount? account)
    {
        if (account is null || !account.IsEnabled
            || account.SecretKeyEncrypted is null
            || account.HmacSecretEncrypted is null
            || account.PublicKey is null)
            return null;

        var integrationIds = new[]
            {
                account.CardIntegrationId, account.WalletIntegrationId,
                account.InstaPayIntegrationId, account.MeezaIntegrationId
            }
            .Where(id => id is > 0).Select(id => id!.Value).ToArray();

        return new PaymentGatewayCredentials(
            account.Provider,
            account.Environment,
            SecretKey: secretProtector.Unprotect(account.SecretKeyEncrypted),
            PublicKey: account.PublicKey,
            HmacSecret: secretProtector.Unprotect(account.HmacSecretEncrypted),
            PreviousHmacSecret: account.PreviousHmacSecretEncrypted is { } prev ? secretProtector.Unprotect(prev) : null,
            PreviousHmacValidUntilUtc: account.PreviousHmacValidUntilUtc,
            IntegrationIds: integrationIds,
            ApiKey: null); // refunds deferred (design D1) — API key is not stored in v1
    }

    private PaymentGatewayCredentials? Map(KashierAccount? account)
    {
        if (account is null || !account.IsEnabled
            || account.SecretKeyEncrypted is null
            || account.ApiKeyEncrypted is null
            || account.MerchantId is null)
            return null;

        return new PaymentGatewayCredentials(
            PaymentProvider.Kashier,
            account.Environment,
            SecretKey: secretProtector.Unprotect(account.SecretKeyEncrypted),
            PublicKey: account.MerchantId,
            HmacSecret: secretProtector.Unprotect(account.ApiKeyEncrypted),
            PreviousHmacSecret: null,
            PreviousHmacValidUntilUtc: null,
            IntegrationIds: [],
            ApiKey: null);
    }
}
