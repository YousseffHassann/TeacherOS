namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// The platform's own TeraBox account, used for lesson videos when no R2 bucket is set.
/// The values come from a browser signed in to that account at <see cref="BaseUrl"/>; only
/// <see cref="Ndus"/> is required, and it stops working when that browser session ends.
/// </summary>
public sealed class TeraboxOptions
{
    public const string SectionName = "Terabox";

    /// <summary>The <c>ndus</c> cookie: the session itself. A whole Cookie header containing
    /// <c>ndus=</c> is accepted too.</summary>
    public string Ndus { get; set; } = "";
    /// <summary>Optional: read from TeraBox's home page when empty or expired.</summary>
    public string JsToken { get; set; } = "";
    public string AppId { get; set; } = "250528";
    /// <summary>Optional <c>browserid</c> cookie, sent along with <see cref="Ndus"/>.</summary>
    public string BrowserId { get; set; } = "";
    /// <summary>Folder in the TeraBox drive that holds this app's files.</summary>
    public string RemoteDirectory { get; set; } = "/TeacherOS";
    public string BaseUrl { get; set; } = "https://www.1024terabox.com";
}
