namespace TeacherOS.Infrastructure.LiveStream;

/// <summary>
/// The platform's own Cloudflare Stream account, used for protected live lessons. One
/// account serves every center that a platform admin switches the feature on for; nothing
/// here is per center. All five values empty = protected live off (YouTube links still work).
/// </summary>
public sealed class CloudflareStreamOptions
{
    public const string SectionName = "LiveStream:Cloudflare";

    public string AccountId { get; set; } = "";
    /// <summary>API token with the "Stream: Edit" permission.</summary>
    public string ApiToken { get; set; } = "";
    /// <summary>The code in the account's playback host, customer-CODE.cloudflarestream.com
    /// (the whole host name is accepted too).</summary>
    public string CustomerCode { get; set; } = "";
    /// <summary>Id of a Stream signing key (POST /stream/keys).</summary>
    public string SigningKeyId { get; set; } = "";
    /// <summary>That key's "pem" value exactly as the API returned it (base64 of the PEM);
    /// a plain PEM is accepted as well.</summary>
    public string SigningKeyPem { get; set; } = "";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(ApiToken)
        && !string.IsNullOrWhiteSpace(CustomerCode) && !string.IsNullOrWhiteSpace(SigningKeyId)
        && !string.IsNullOrWhiteSpace(SigningKeyPem);

    /// <summary>The settings as configuration keys, for the half-configured startup check.</summary>
    public static readonly string[] Keys =
        [nameof(AccountId), nameof(ApiToken), nameof(CustomerCode), nameof(SigningKeyId), nameof(SigningKeyPem)];
}
