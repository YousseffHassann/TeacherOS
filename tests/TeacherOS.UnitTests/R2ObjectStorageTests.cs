using System.Net;
using Amazon.Runtime;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Storage;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// The R2 client with the network replaced by a recording handler: what matters here is
/// the request it builds for a body that can be read only once, and that read URLs are
/// signed offline. Nothing in these tests reaches Cloudflare.
/// </summary>
public sealed class R2ObjectStorageTests
{
    private static R2ObjectStorage Storage(RecordingHandler? network = null) => new(
        Options.Create(new R2StorageOptions
        {
            AccountId = "acc123", AccessKeyId = "key-id", SecretAccessKey = "secret", Bucket = "lessons-bucket"
        }),
        network is null ? null : new StubHttpClientFactory(network));

    [Fact]
    public void IsOff_UntilEveryRequiredSettingIsPresent()
    {
        using var storage = new R2ObjectStorage(Options.Create(new R2StorageOptions { AccountId = "acc123", Bucket = "b" }));

        Assert.False(storage.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => storage.CreateReadUrl("lessons/a.mp4", TimeSpan.FromHours(1)));
    }

    [Fact]
    public void ReadUrl_IsSignedLocally_ForTheAccountsPrivateEndpoint()
    {
        using var storage = Storage();

        var url = new Uri(storage.CreateReadUrl("lessons/abc.mp4", TimeSpan.FromHours(24))!);

        Assert.Equal("https", url.Scheme);
        Assert.Equal("acc123.r2.cloudflarestorage.com", url.Host);
        Assert.Equal("/lessons-bucket/lessons/abc.mp4", url.AbsolutePath);
        Assert.Contains("X-Amz-Algorithm=AWS4-HMAC-SHA256", url.Query);
        Assert.Contains("X-Amz-Expires=86400", url.Query);
        Assert.Contains("X-Amz-Signature=", url.Query);
        Assert.Contains("%2Fauto%2Fs3%2Faws4_request", url.Query); // R2's region is "auto"
    }

    [Fact]
    public void ReadUrl_IsCappedAtAWeek()
    {
        using var storage = Storage();

        var url = storage.CreateReadUrl("lessons/abc.mp4", TimeSpan.FromDays(30));

        Assert.Contains("X-Amz-Expires=604800", url);
    }

    [Fact]
    public async Task Save_StreamsAOneShotBody_WithItsExactLength_AndTheTrustedContentType()
    {
        var network = new RecordingHandler();
        using var storage = Storage(network);
        var bytes = new byte[300_000];
        Random.Shared.NextBytes(bytes);

        // A request body: forward-only, no Length, no rewinding.
        await using var body = new ForwardOnlyStream(bytes);
        var key = await storage.SaveAsync("lessons", ".MP4", body, bytes.Length, "video/mp4");

        var request = Assert.Single(network.Requests);
        Assert.StartsWith("lessons/", key);
        Assert.EndsWith(".mp4", key);
        Assert.Equal("PUT", request.Method);
        Assert.Equal("https://acc123.r2.cloudflarestorage.com/lessons-bucket/" + key, request.Url);
        Assert.Equal("video/mp4", request.ContentType);
        Assert.Equal(bytes.Length, request.ContentLength);
        Assert.Equal(bytes, request.Body); // sent raw: no chunk-signing framing around it
        Assert.Equal("UNSIGNED-PAYLOAD", request.PayloadHash);
    }

    [Fact]
    public async Task Delete_TargetsTheObjectInTheBucket()
    {
        var network = new RecordingHandler();
        using var storage = Storage(network);

        await storage.DeleteAsync("lessons/abc.mp4");

        var request = Assert.Single(network.Requests);
        Assert.Equal("DELETE", request.Method);
        Assert.Equal("https://acc123.r2.cloudflarestorage.com/lessons-bucket/lessons/abc.mp4", request.Url);
    }

    private sealed record ReceivedRequest(
        string Method, string Url, string? ContentType, long? ContentLength, string? PayloadHash, byte[] Body);

    /// <summary>Records each request and answers it with an empty success.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<ReceivedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
            Requests.Add(new ReceivedRequest(
                request.Method.Method, request.RequestUri!.AbsoluteUri,
                request.Content?.Headers.ContentType?.ToString(), request.Content?.Headers.ContentLength,
                request.Headers.TryGetValues("x-amz-content-sha256", out var hash) ? hash.Single() : null,
                body));
            return new HttpResponseMessage(
                request.Method == HttpMethod.Delete ? HttpStatusCode.NoContent : HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent([])
            };
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);
    }

    private sealed class ForwardOnlyStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => _inner.ReadAsync(buffer, ct);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
