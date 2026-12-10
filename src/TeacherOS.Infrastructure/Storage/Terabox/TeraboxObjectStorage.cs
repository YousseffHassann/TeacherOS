using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// Lesson videos in the platform's TeraBox drive. TeraBox share links are public and cannot
/// be signed per viewer, so nothing here hands out a TeraBox URL: the token-guarded stream
/// endpoint relays the bytes itself, range by range, so the player can seek.
///
/// Keys look like <c>terabox:{fsId}:{remotePath}</c>; the prefix is what routes a stored
/// video back to this provider when R2 is configured too.
/// </summary>
public sealed class TeraboxObjectStorage(
    ITeraboxClient client,
    IOptions<TeraboxOptions> options,
    IOptions<StorageOptions> storageOptions) : IObjectStorage
{
    public const string KeyPrefix = "terabox:";

    public bool IsConfigured => client.IsConfigured;

    public async Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default)
    {
        var remoteName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var remoteDirectory = $"{NormalizeDirectory(options.Value.RemoteDirectory)}/{category}";

        // TeraBox wants every block's hash before the first byte is sent, so the upload is
        // spooled to disk first — under the storage root, which the host is known to let the
        // app write to — and removed whatever happens.
        var spoolDirectory = Path.Combine(Path.GetFullPath(storageOptions.Value.RootPath), ".uploads");
        Directory.CreateDirectory(spoolDirectory);
        var spoolPath = Path.Combine(spoolDirectory, remoteName);
        try
        {
            await using (var spool = File.Create(spoolPath))
                await content.CopyToAsync(spool, ct);

            var result = await client.UploadAsync(spoolPath, remoteDirectory, remoteName, ct);
            return FormatKey(result.FsId, result.RemotePath);
        }
        finally
        {
            File.Delete(spoolPath);
        }
    }

    public bool CanRead(string key) => IsConfigured && TryParseKey(key, out _, out _);

    public Task DeleteAsync(string key, CancellationToken ct = default) =>
        client.DeleteAsync(ParseKey(key).RemotePath, ct);

    /// <summary>TeraBox has no per-viewer signed URLs: always relay.</summary>
    public string? CreateReadUrl(string key, TimeSpan lifetime) => null;

    public Task<ObjectRange> OpenRangeAsync(string key, long? start, long? end, CancellationToken ct = default)
    {
        var (fsId, remotePath) = ParseKey(key);
        return client.OpenRangeAsync(fsId, remotePath, start, end, ct);
    }

    public static bool IsTeraboxKey(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal);

    public static string FormatKey(long fsId, string remotePath) => $"{KeyPrefix}{fsId}:{remotePath}";

    public static bool TryParseKey(string key, out long fsId, out string remotePath)
    {
        fsId = 0;
        remotePath = "";
        if (!IsTeraboxKey(key)) return false;
        var rest = key[KeyPrefix.Length..];
        var colon = rest.IndexOf(':');
        if (colon <= 0 || !long.TryParse(rest[..colon], out fsId)) return false;
        remotePath = rest[(colon + 1)..];
        return remotePath.Length > 0;
    }

    private static (long FsId, string RemotePath) ParseKey(string key) =>
        TryParseKey(key, out var fsId, out var remotePath)
            ? (fsId, remotePath)
            : throw new InvalidOperationException("Not a TeraBox storage key.");

    private static string NormalizeDirectory(string? directory)
    {
        var normalized = (directory ?? "").Replace('\\', '/').Trim().TrimEnd('/');
        return normalized.StartsWith('/') ? normalized : "/" + normalized;
    }
}
