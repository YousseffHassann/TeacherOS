namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// Server-level NexusWa settings. TeacherOS is one NexusWa <em>tenant</em>: a single
/// API key covers every center, and each center that links a number becomes one NexusWa
/// <em>instance</em> under it (id stored per center on <c>Tenant.NexusWaInstanceId</c>).
/// Everything empty = the NexusWa pilot is off; the per-center gateway flag can then do
/// nothing, and the classic WaPilot path is untouched.
/// </summary>
public sealed class NexusWaOptions
{
    public const string SectionName = "NexusWa";

    /// <summary>No default host on purpose: the service is not publicly deployed yet and
    /// its first hostname (a Cloudflare Tunnel) is expected to change. Configuration only.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Tenant-scoped key ("nwa_live_&lt;keyId&gt;_&lt;secret&gt;"), shown once at creation.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>The "whsec_…" secret returned once when the webhook endpoint is registered
    /// with NexusWa. Empty = the webhook endpoint rejects everything (fail closed).</summary>
    public string WebhookSecret { get; set; } = "";
}
