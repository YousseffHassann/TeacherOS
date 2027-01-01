using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Application.Payments;

/// <summary>One way to pay, as the payer picks it.</summary>
public enum OnlinePaymentChannel
{
    /// <summary>Paymob's hosted checkout.</summary>
    Paymob = 1,
    /// <summary>Kashier's hosted checkout (card and/or wallet).</summary>
    Kashier = 2,
    /// <summary>Cash at a kiosk against a reference code (Kashier → Basata).</summary>
    Kiosk = 3
}

public sealed record PaymentOptionDto(OnlinePaymentChannel Channel, IReadOnlyList<OnlinePaymentMethod> Methods);

/// <summary>What a center offers right now, all of it in ONE environment.</summary>
public sealed record AvailablePaymentOptions(PaymentEnvironment Environment, IReadOnlyList<PaymentOptionDto> Options)
{
    public static readonly AvailablePaymentOptions None = new(PaymentEnvironment.Live, []);

    public PaymentOptionDto? Find(OnlinePaymentChannel channel) => Options.FirstOrDefault(o => o.Channel == channel);
}

/// <summary>
/// The single answer to "how can this center's families pay online?", across every provider the
/// center connected.
/// </summary>
public interface IOnlinePaymentOptions
{
    Task<AvailablePaymentOptions> GetAsync(CancellationToken ct = default);
    /// <summary>Whether the current center offers at least one way to pay online.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct = default);
}

public sealed class OnlinePaymentOptions(
    IRepository<PaymobAccount> paymobAccounts,
    IRepository<KashierAccount> kashierAccounts,
    ICurrentUser currentUser,
    IOptions<KashierOptions> kashierOptions) : IOnlinePaymentOptions
{
    public async Task<AvailablePaymentOptions> GetAsync(CancellationToken ct = default)
    {
        if (currentUser.TenantId is null) return AvailablePaymentOptions.None;

        var paymob = await paymobAccounts.Query()
            .Where(a => a.Provider == PaymentProvider.Paymob && a.IsEnabled
                && a.SecretKeyEncrypted != null && a.HmacSecretEncrypted != null && a.PublicKey != null)
            .ToListAsync(ct);
        var kashier = kashierOptions.Value.Enabled
            ? await kashierAccounts.Query()
                .Where(a => a.IsEnabled
                    && a.SecretKeyEncrypted != null && a.ApiKeyEncrypted != null && a.MerchantId != null)
                .ToListAsync(ct)
            : [];

        // One live account anywhere puts the whole center live: a sandbox account of the OTHER
        // provider must not sit next to it, or a test card would settle a real balance.
        var environment =
            paymob.Any(a => a.Environment == PaymentEnvironment.Live) || kashier.Any(a => a.Environment == PaymentEnvironment.Live)
                ? PaymentEnvironment.Live
                : PaymentEnvironment.Test;

        var options = new List<PaymentOptionDto>();
        if (paymob.FirstOrDefault(a => a.Environment == environment) is { } p)
            options.Add(new PaymentOptionDto(OnlinePaymentChannel.Paymob, PaymobMethods(p)));
        if (kashier.FirstOrDefault(a => a.Environment == environment) is { } k)
        {
            var hosted = HostedMethods(k);
            if (hosted.Count > 0)
                options.Add(new PaymentOptionDto(OnlinePaymentChannel.Kashier, hosted));
            if (k.KioskEnabled)
                options.Add(new PaymentOptionDto(OnlinePaymentChannel.Kiosk, [OnlinePaymentMethod.Kiosk]));
        }
        return new AvailablePaymentOptions(environment, options);
    }

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default) =>
        (await GetAsync(ct)).Options.Count > 0;

    private static List<OnlinePaymentMethod> PaymobMethods(PaymobAccount a)
    {
        var methods = new List<OnlinePaymentMethod>();
        if (a.CardIntegrationId is > 0) methods.Add(OnlinePaymentMethod.Card);
        if (a.WalletIntegrationId is > 0) methods.Add(OnlinePaymentMethod.Wallet);
        if (a.InstaPayIntegrationId is > 0) methods.Add(OnlinePaymentMethod.InstaPay);
        if (a.MeezaIntegrationId is > 0) methods.Add(OnlinePaymentMethod.Meeza);
        return methods;
    }

    private static List<OnlinePaymentMethod> HostedMethods(KashierAccount a)
    {
        var methods = new List<OnlinePaymentMethod>();
        if (a.CardEnabled) methods.Add(OnlinePaymentMethod.Card);
        if (a.WalletEnabled) methods.Add(OnlinePaymentMethod.Wallet);
        return methods;
    }
}
