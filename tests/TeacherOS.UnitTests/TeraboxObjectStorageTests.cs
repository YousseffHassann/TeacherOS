using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Storage;
using TeacherOS.Infrastructure.Storage.Terabox;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// The TeraBox storage around a scripted client: key format, the spool file's life, and
/// which drive path every call targets. The TeraBox protocol itself is the client's job.
/// </summary>
public sealed class TeraboxObjectStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"teacheros-terabox-{Guid.NewGuid():N}");
    private readonly FakeTeraboxClient _client = new();
    private readonly TeraboxObjectStorage _storage;

    public TeraboxObjectStorageTests()
    {
        _storage = new TeraboxObjectStorage(
            _client,
            Options.Create(new TeraboxOptions { RemoteDirectory = "TeacherOS/" }),
            Options.Create(new StorageOptions { RootPath = _root }));
    }

    [Fact]
    public async Task Save_UploadsTheWholeBody_IntoTheCategoryFolder_AndReturnsAPrefixedKey()
    {
        var bytes = new byte[100_000];
        Random.Shared.NextBytes(bytes);

        var key = await _storage.SaveAsync("lessons", ".MP4", new MemoryStream(bytes), bytes.Length, "video/mp4");

        var upload = Assert.Single(_client.Uploads);
        Assert.Equal("/TeacherOS/lessons", upload.RemoteDirectory);
        Assert.EndsWith(".mp4", upload.RemoteName);
        Assert.Equal(bytes, upload.Bytes);
        Assert.Equal($"terabox:{FakeTeraboxClient.FsId}:/TeacherOS/lessons/{upload.RemoteName}", key);
        Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories)); // spool removed
    }

    [Fact]
    public async Task Save_RemovesTheSpoolFile_WhenTheUploadFails()
    {
        _client.FailUploads = true;

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            _storage.SaveAsync("lessons", ".mp4", new MemoryStream([1, 2, 3]), 3, "video/mp4"));

        Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Reads_AndDeletes_TargetThePathInTheKey_EvenWhenItHoldsColons()
    {
        const string key = "terabox:4242:/TeacherOS/lessons/a:b.mp4";

        Assert.True(_storage.CanRead(key));
        Assert.Null(_storage.CreateReadUrl(key, TimeSpan.FromHours(1))); // always relayed
        await using (await _storage.OpenRangeAsync(key, 10, 19)) { }
        await _storage.DeleteAsync(key);

        Assert.Equal((4242L, "/TeacherOS/lessons/a:b.mp4", (long?)10, (long?)19), Assert.Single(_client.RangesOpened));
        Assert.Equal("/TeacherOS/lessons/a:b.mp4", Assert.Single(_client.Deleted));
    }

    [Theory]
    [InlineData("lessons/abc.mp4")] // an R2 key
    [InlineData("terabox:notanumber:/x.mp4")]
    [InlineData("terabox:12:")]
    public void CanRead_IsFalse_ForAKeyThatIsNotTeraBoxs(string key) => Assert.False(_storage.CanRead(key));

    [Fact]
    public void CanRead_IsFalse_WhileTheClientIsNotConfigured()
    {
        _client.IsConfigured = false;

        Assert.False(_storage.CanRead("terabox:1:/TeacherOS/lessons/a.mp4"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeTeraboxClient : ITeraboxClient
    {
        public const long FsId = 987654321012345;
        public bool IsConfigured { get; set; } = true;
        public bool FailUploads { get; set; }
        public List<(string RemoteDirectory, string RemoteName, byte[] Bytes)> Uploads { get; } = [];
        public List<(long FsId, string RemotePath, long? Start, long? End)> RangesOpened { get; } = [];
        public List<string> Deleted { get; } = [];

        public async Task<TeraboxUploadResult> UploadAsync(
            string localPath, string remoteDirectory, string remoteName, CancellationToken ct = default)
        {
            if (FailUploads) throw new HttpRequestException("TeraBox is unreachable.");
            Uploads.Add((remoteDirectory, remoteName, await File.ReadAllBytesAsync(localPath, ct)));
            return new TeraboxUploadResult(FsId, $"{remoteDirectory}/{remoteName}");
        }

        public Task<ObjectRange> OpenRangeAsync(
            long fsId, string remotePath, long? start, long? end, CancellationToken ct = default)
        {
            RangesOpened.Add((fsId, remotePath, start, end));
            return Task.FromResult(new ObjectRange(new MemoryStream(new byte[10]), start ?? 0, end ?? 9, 100));
        }

        public Task DeleteAsync(string remotePath, CancellationToken ct = default)
        {
            Deleted.Add(remotePath);
            return Task.CompletedTask;
        }
    }
}

/// <summary>New videos go to R2 when it is set, else TeraBox; reads follow the stored key.</summary>
public sealed class ObjectStorageRouterTests
{
    private readonly FakeObjectStorage _r2 = new() { IsConfigured = true };
    private readonly FakeObjectStorage _terabox = new() { IsConfigured = true, SignsUrls = false };

    private ObjectStorageRouter Router => new(_r2, _terabox);

    [Fact]
    public async Task Save_PrefersR2_WhenBothAreConfigured()
    {
        await Router.SaveAsync("lessons", ".mp4", new MemoryStream([1]), 1, "video/mp4");

        Assert.Single(_r2.Objects);
        Assert.Empty(_terabox.Objects);
    }

    [Fact]
    public async Task Save_UsesTeraBox_WhenR2IsNotConfigured()
    {
        _r2.IsConfigured = false;

        Assert.True(Router.IsConfigured);
        await Router.SaveAsync("lessons", ".mp4", new MemoryStream([1]), 1, "video/mp4");

        Assert.Empty(_r2.Objects);
        Assert.Single(_terabox.Objects);
    }

    [Fact]
    public void IsOff_WhenNeitherIsConfigured()
    {
        _r2.IsConfigured = false;
        _terabox.IsConfigured = false;

        Assert.False(Router.IsConfigured);
    }

    [Fact]
    public async Task ReadsAndDeletes_FollowTheKey_NotTheCurrentPreference()
    {
        const string teraboxKey = "terabox:1:/TeacherOS/lessons/a.mp4";
        _terabox.Objects[teraboxKey] = ([1, 2, 3], 3, "video/mp4");

        Assert.Null(Router.CreateReadUrl(teraboxKey, TimeSpan.FromHours(1)));
        Assert.NotNull(Router.CreateReadUrl("lessons/b.mp4", TimeSpan.FromHours(1)));
        await Router.DeleteAsync(teraboxKey);

        Assert.Equal(new[] { teraboxKey }, _terabox.Deleted);
        Assert.Empty(_r2.Deleted);
    }

    [Fact]
    public void CanRead_AsksTheProviderThatHoldsTheKey()
    {
        _terabox.IsConfigured = false;

        Assert.False(Router.CanRead("terabox:1:/TeacherOS/lessons/a.mp4"));
        Assert.True(Router.CanRead("lessons/b.mp4"));
    }
}
