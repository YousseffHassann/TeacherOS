namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// The platform's own TeraBox account, used for lesson videos when no R2 bucket is set.
/// Session values (Ndus, JsToken, BdsToken, BrowserId) come from a signed-in browser;
/// the Client*/PrivateSecret/AccessToken/RefreshToken values are for TeraBox's open-platform
/// API. Which of them are required is decided by <see cref="ITeraboxClient.IsConfigured"/>.
/// </summary>
public sealed class TeraboxOptions
{
    public const string SectionName = "Terabox";

    public string Ndus { get; set; } = "";
    public string JsToken { get; set; } = "";
    public string AppId { get; set; } = "250528";
    public string BdsToken { get; set; } = "";
    public string BrowserId { get; set; } = "";
    /// <summary>Folder in the TeraBox drive that holds this app's files.</summary>
    public string RemoteDirectory { get; set; } = "/TeacherOS";
    public string BaseUrl { get; set; } = "https://www.1024terabox.com";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string PrivateSecret { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
}
