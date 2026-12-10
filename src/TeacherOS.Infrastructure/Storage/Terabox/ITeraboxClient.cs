using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// The calls <see cref="TeraboxObjectStorage"/> needs from TeraBox. TeraBox has no supported
/// server API, so the implementation speaks its web/open-platform protocol; keeping it behind
/// this seam lets the storage logic be tested without the network.
/// </summary>
public interface ITeraboxClient
{
    /// <summary>False until the credentials the client needs are present.</summary>
    bool IsConfigured { get; }

    /// <summary>Uploads a local file into <paramref name="remoteDirectory"/> as
    /// <paramref name="remoteName"/> (TeraBox needs the block hashes up front, so the
    /// whole file must be on disk first).</summary>
    Task<TeraboxUploadResult> UploadAsync(
        string localPath, string remoteDirectory, string remoteName, CancellationToken ct = default);

    /// <summary>Opens bytes <paramref name="start"/>..<paramref name="end"/> (inclusive;
    /// null = from the start / to the end) of a stored file.</summary>
    Task<ObjectRange> OpenRangeAsync(
        long fsId, string remotePath, long? start, long? end, CancellationToken ct = default);

    Task DeleteAsync(string remotePath, CancellationToken ct = default);
}

/// <summary>Where TeraBox put an uploaded file: its file-system id and full drive path.</summary>
public sealed record TeraboxUploadResult(long FsId, string RemotePath);

/// <summary>
/// Stands in until the TeraBox protocol client is added: reports TeraBox as off, so videos
/// keep going to R2 or local disk exactly as before.
/// </summary>
public sealed class UnavailableTeraboxClient : ITeraboxClient
{
    public bool IsConfigured => false;

    public Task<TeraboxUploadResult> UploadAsync(
        string localPath, string remoteDirectory, string remoteName, CancellationToken ct = default) =>
        throw NotAvailable();

    public Task<ObjectRange> OpenRangeAsync(
        long fsId, string remotePath, long? start, long? end, CancellationToken ct = default) =>
        throw NotAvailable();

    public Task DeleteAsync(string remotePath, CancellationToken ct = default) => throw NotAvailable();

    private static InvalidOperationException NotAvailable() =>
        new("No TeraBox client is installed in this build.");
}
