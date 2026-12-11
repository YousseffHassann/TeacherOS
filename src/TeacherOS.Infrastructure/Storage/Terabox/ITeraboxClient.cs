using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// The calls <see cref="TeraboxObjectStorage"/> needs from TeraBox. TeraBox has no supported
/// server API, so <see cref="TeraboxClient"/> speaks its web protocol; keeping it behind
/// this seam lets the storage logic be tested without the network.
/// </summary>
public interface ITeraboxClient
{
    /// <summary>False until the account's session cookie (Terabox:Ndus) is set.</summary>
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
