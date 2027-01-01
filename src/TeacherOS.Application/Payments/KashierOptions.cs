namespace TeacherOS.Application.Payments;

/// <summary>
/// Platform-level (NON-secret) Kashier configuration. Merchant keys are per-center and never live
/// here — they are stored encrypted on <c>KashierAccount</c>.
/// </summary>
public sealed class KashierOptions
{
    public const string SectionName = "Payments:Kashier";

    /// <summary>Feature flag. Off: centers cannot save Kashier keys and payers are not offered it,
    /// but webhooks for payments already started are still credited (money is never dropped).</summary>
    public bool Enabled { get; set; }

    /// <summary>Payment sessions and order lookup.</summary>
    public string LiveApiBaseUrl { get; set; } = "https://api.kashier.io";
    public string TestApiBaseUrl { get; set; } = "https://test-api.kashier.io";

    /// <summary>Direct API — generates the kiosk reference codes.</summary>
    public string LiveOrdersBaseUrl { get; set; } = "https://fep.kashier.io";
    public string TestOrdersBaseUrl { get; set; } = "https://test-fep.kashier.io";

    /// <summary>This server's public outbound IPv4. Kashier only accepts a secret key from the
    /// addresses on its allow-list, so the settings page shows this to the center when it is set.</summary>
    public string ServerIpAddress { get; set; } = "";
}
