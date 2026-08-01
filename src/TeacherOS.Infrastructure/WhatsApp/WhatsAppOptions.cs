namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>Which linked-number gateway backs <c>IWhatsAppSender</c>.</summary>
public enum WhatsAppProvider
{
    /// <summary>WaPilot (https://wapilot.net) — the default.</summary>
    WaPilot,

    /// <summary>Green-API — kept so centers linked before the switch keep sending.</summary>
    GreenApi,
}

public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    public WhatsAppProvider Provider { get; set; } = WhatsAppProvider.WaPilot;

    /// <summary>Server-level fallback instance; empty = only per-center instances send.</summary>
    public string IdInstance { get; set; } = "";
    public string ApiToken { get; set; } = "";

    /// <summary>Empty = the active provider's own default host.</summary>
    public string BaseUrl { get; set; } = "";
}
