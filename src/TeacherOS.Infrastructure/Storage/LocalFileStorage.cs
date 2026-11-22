using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Root for protected files. Must NOT be under wwwroot or any static-file mapping.</summary>
    public string RootPath { get; set; } = "storage";
}

/// <summary>
/// Local-disk implementation of private storage. Stored names are random GUIDs — user
/// input never touches the path (no traversal), and nothing under the root is ever
/// exposed by static file middleware. Swap for a cloud implementation later.
/// </summary>
public sealed class LocalFileStorage(IOptions<StorageOptions> options) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(options.Value.RootPath);

    public async Task<string> SaveAsync(string category, string extension, Stream content, CancellationToken ct = default)
    {
        var relative = Path.Combine(category, $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}");
        var fullPath = GetPhysicalPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        try
        {
            await using var target = File.Create(fullPath);
            await content.CopyToAsync(target, ct);
            return relative;
        }
        catch
        {
            // Interrupted uploads must not consume the shared host's limited disk space.
            File.Delete(fullPath);
            throw;
        }
    }

    public string GetPhysicalPath(string storedPath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(_root, storedPath));
        // Defense in depth: a stored path can never escape the storage root.
        if (!fullPath.StartsWith(_root, StringComparison.Ordinal))
            throw new InvalidOperationException("Stored path escapes the storage root.");
        return fullPath;
    }

    public Stream OpenRead(string storedPath) =>
        File.OpenRead(GetPhysicalPath(storedPath));

    public bool Exists(string storedPath) => File.Exists(GetPhysicalPath(storedPath));

    public void Delete(string storedPath)
    {
        var fullPath = GetPhysicalPath(storedPath);
        if (File.Exists(fullPath))
            File.Delete(fullPath);
    }
}
