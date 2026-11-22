using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Storage;
using Xunit;

namespace TeacherOS.UnitTests;

public sealed class LocalFileStorageTests
{
    [Fact]
    public async Task Save_InterruptedAfterPartialWrite_RemovesIncompleteFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"teacheros-upload-{Guid.NewGuid():N}");
        var storage = new LocalFileStorage(Options.Create(new StorageOptions { RootPath = root }));
        try
        {
            using var content = new InterruptedStream();
            await Assert.ThrowsAsync<IOException>(() => storage.SaveAsync("lessons", ".mp4", content));
            Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class InterruptedStream : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 1, 2, 3 }, cancellationToken);
            throw new IOException("Connection interrupted");
        }
    }
}
