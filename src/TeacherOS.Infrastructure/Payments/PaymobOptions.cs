namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Platform-level (NON-secret) Paymob host configuration. Merchant keys are per-tenant and never
/// live here — they are stored encrypted on <c>PaymobAccount</c>. <see cref="Enabled"/> is the
/// global feature flag that keeps the online-payment surface dark until we switch it on.
/// </summary>
public sealed class PaymobOptions
{
    public const string SectionName = "Payments:Paymob";

    /// <summary>Master feature flag. Phase A ships with this false (schema + settings only).</summary>
    public bool Enabled { get; set; }

    /// <summary>Paymob accept host — used by the gateway/webhook adapters (Phase B).</summary>
    public string BaseUrl { get; set; } = "https://accept.paymob.com";

    /// <summary>Unified Checkout page the payer is redirected to (publicKey + clientSecret appended).</summary>
    public string CheckoutBaseUrl { get; set; } = "https://accept.paymob.com/unifiedcheckout/";
}
