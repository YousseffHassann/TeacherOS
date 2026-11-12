namespace TeacherOS.Application.Billing;

/// <summary>
/// Platform-subscription billing: every center pays TeacherOS a monthly fee to keep using the
/// platform (this replaced the old per-deployment serial license). The Paymob* values here are
/// the PLATFORM's own merchant account — money flows to TeacherOS, not to a center — which is
/// why they live in server configuration and never in tenant storage.
/// </summary>
public sealed class PlatformBillingOptions
{
    public const string SectionName = "PlatformBilling";

    /// <summary>Per-student monthly fee for centers that have no per-tenant price set, in EGP.
    /// A center's monthly fee = its billable students × its per-student price.</summary>
    public decimal DefaultPricePerStudentEgp { get; set; } = 10;

    /// <summary>Free trial granted when a center is approved.</summary>
    public int TrialDays { get; set; } = 30;

    /// <summary>Days after expiry during which the center still works (with a warning banner)
    /// before every request is blocked.</summary>
    public int GraceDays { get; set; } = 7;

    /// <summary>Offer in-app card/wallet checkout through the platform's Paymob account.
    /// Off = manual payments only (admin records them).</summary>
    public bool PaymobEnabled { get; set; }

    public string? PaymobSecretKey { get; set; }
    public string? PaymobPublicKey { get; set; }
    public string? PaymobHmacSecret { get; set; }
    public int[] PaymobIntegrationIds { get; set; } = [];
    /// <summary>"Test" or "Live".</summary>
    public string PaymobEnvironment { get; set; } = "Test";
}
