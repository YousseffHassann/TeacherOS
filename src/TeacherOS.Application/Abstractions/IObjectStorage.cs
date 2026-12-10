namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Remote storage for lesson videos (Cloudflare R2 or TeraBox), so they do not fill the web
/// host's disk. Nothing stored here has a public address: the only way in is the same
/// token-guarded stream endpoint that serves local files, which either redirects to a signed,
/// expiring URL (<see cref="CreateReadUrl"/>) or relays the bytes itself
/// (<see cref="OpenRangeAsync"/>) for a provider that cannot sign URLs.
/// </summary>
public interface IObjectStorage
{
    /// <summary>False until a provider is configured; uploads then keep going to
    /// <see cref="IFileStorage"/>, and saving here throws.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Stores the content under a random key and returns that key. <paramref name="length"/>
    /// must be the exact byte count; the content may be a non-seekable request body.
    /// </summary>
    Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default);

    /// <summary>True when the provider that holds <paramref name="key"/> is configured,
    /// so the object can be read and deleted.</summary>
    bool CanRead(string key);

    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// A signed GET URL valid for <paramref name="lifetime"/> (capped by the provider), signed
    /// locally with no provider call — or null when the provider has no signed URLs and the
    /// bytes must be relayed through <see cref="OpenRangeAsync"/>.
    /// </summary>
    string? CreateReadUrl(string key, TimeSpan lifetime);

    /// <summary>
    /// Opens the object's bytes from <paramref name="start"/> to <paramref name="end"/>
    /// (inclusive; null start = from the beginning, null end = to the end of the object).
    /// </summary>
    Task<ObjectRange> OpenRangeAsync(string key, long? start, long? end, CancellationToken ct = default);
}

/// <summary>Bytes <paramref name="Start"/>..<paramref name="End"/> (inclusive) of an object
/// of <paramref name="TotalLength"/> bytes. Disposing it closes the provider's response.</summary>
public sealed record ObjectRange(Stream Content, long Start, long End, long TotalLength) : IAsyncDisposable
{
    public long Length => End - Start + 1;

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
