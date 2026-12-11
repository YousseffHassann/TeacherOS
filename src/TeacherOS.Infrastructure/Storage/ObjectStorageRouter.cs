using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage;

/// <summary>
/// The one <see cref="IObjectStorage"/> the app sees. New videos go to R2 when it is
/// configured (signed URLs, no relaying), otherwise to TeraBox. Reads and deletes follow the
/// stored key — TeraBox keys carry a prefix — so videos keep playing from wherever they were
/// saved after the other provider is switched on.
/// </summary>
public sealed class ObjectStorageRouter(IObjectStorage r2, IObjectStorage terabox) : IObjectStorage
{
    public bool IsConfigured => r2.IsConfigured || terabox.IsConfigured;

    public Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default) =>
        (r2.IsConfigured ? r2 : terabox).SaveAsync(category, extension, content, length, contentType, ct);

    public bool CanRead(string key) => For(key).CanRead(key);

    public Task DeleteAsync(string key, CancellationToken ct = default) => For(key).DeleteAsync(key, ct);

    public string? CreateReadUrl(string key, TimeSpan lifetime) => For(key).CreateReadUrl(key, lifetime);

    public Task<ObjectRange> OpenRangeAsync(string key, long? start, long? end, CancellationToken ct = default) =>
        For(key).OpenRangeAsync(key, start, end, ct);

    private IObjectStorage For(string key) => Terabox.TeraboxObjectStorage.IsTeraboxKey(key) ? terabox : r2;
}
