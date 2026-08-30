namespace TeacherOS.Infrastructure.WhatsApp;

public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    /// <summary>Server-level fallback instance; empty = only per-center instances send.</summary>
    public string IdInstance { get; set; } = "";
    public string ApiToken { get; set; } = "";

    /// <summary>Empty = WaPilot's own default host.</summary>
    public string BaseUrl { get; set; } = "";
}
