namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Private object storage at a cloud provider (Cloudflare R2), used for lesson videos so
/// they neither fill the web host's disk nor stream through it. The bucket is never public:
/// the only way to read an object is a signed URL that expires, handed out by the same
/// token-guarded stream endpoint that serves local files.
/// </summary>
public interface IObjectStorage
{
    /// <summary>False until the bucket is configured; every other member throws in that
    /// state, and uploads keep going to <see cref="IFileStorage"/>.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Streams the content into the bucket under a random key and returns that key.
    /// <paramref name="length"/> must be the exact byte count — the content is sent as it
    /// is read, never buffered, so it may be a non-seekable request body.
    /// </summary>
    Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default);

    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// A signed GET URL for the object, valid for <paramref name="lifetime"/> (the provider
    /// caps it at 7 days). Signed locally — no provider call.
    /// </summary>
    string CreateReadUrl(string key, TimeSpan lifetime);
}
