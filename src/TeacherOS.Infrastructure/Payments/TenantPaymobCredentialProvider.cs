using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Resolves a tenant's <see cref="PaymobAccount"/> and decrypts its secrets into transient
/// <see cref="PaymentGatewayCredentials"/>. The webhook path (<see cref="GetForTenantAsync"/>)
/// bypasses the global tenant filter because the anonymous callback carries no principal — but it
/// always filters by the explicit tenant id resolved from the stored intent, never trusting the
/// callback. Returns null when no enabled, fully-configured account exists.
/// </summary>
public sealed class TenantPaymobCredentialProvider(
    AppDbContext db,
    ICurrentUser currentUser,
    ISecretProtector secretProtector) : IPaymentGatewayCredentialProvider
{
    public async Task<PaymentGatewayCredentials?> GetForCurrentTenantAsync(
        PaymentEnvironment environment, CancellationToken ct = default)
    {
        if (currentUser.TenantId is null) return null;
        var account = await db.PaymobAccounts
            .FirstOrDefaultAsync(a => a.Environment == environment && a.Provider == PaymentProvider.Paymob, ct);
        return Map(account);
    }

    public async Task<PaymentGatewayCredentials?> GetForTenantAsync(
        Guid tenantId, PaymentEnvironment environment, CancellationToken ct = default)
    {
        var account = await db.PaymobAccounts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a =>
                a.TenantId == tenantId && a.Environment == environment && a.Provider == PaymentProvider.Paymob, ct);
        return Map(account);
    }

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
}
