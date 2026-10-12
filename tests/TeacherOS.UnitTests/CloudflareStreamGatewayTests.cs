using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.LiveStream;
using TeacherOS.Infrastructure.Security;
using Xunit;

namespace TeacherOS.UnitTests;

public class CloudflareStreamGatewayTests : IDisposable
{
    private const string Api = "https://api.cloudflare.com/client/v4/accounts/acct-1/stream";

    private readonly RSA _key = RSA.Create(2048);
    private readonly FakeClock _clock = new();

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> route) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string Body, string? Auth)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((
                request.Method,
                request.RequestUri!.ToString(),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct),
                request.Headers.Authorization?.ToString()));
            return route(request);
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static HttpResponseMessage Result(string resultJson) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{ "success": true, "errors": [], "result": {{resultJson}} }""", Encoding.UTF8, "application/json")
        };

    /// <summary>The signing key the way the Stream API hands it out: the PEM, base64-encoded.</summary>
    private string PemAsCloudflareReturnsIt() =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(_key.ExportRSAPrivateKeyPem()));

    private CloudflareStreamGateway Build(RecordingHandler? handler = null, Action<CloudflareStreamOptions>? configure = null)
    {
        var options = new CloudflareStreamOptions
        {
            AccountId = "acct-1",
            ApiToken = "api-token",
            CustomerCode = "abc123",
            SigningKeyId = "key-1",
            SigningKeyPem = PemAsCloudflareReturnsIt()
        };
        configure?.Invoke(options);
        return new CloudflareStreamGateway(
            new StubFactory(new HttpClient(handler ?? new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            Options.Create(options), _clock);
    }

    [Fact]
    public void IsConfigured_NeedsEverySetting()
    {
        Assert.True(Build().IsConfigured);
        Assert.False(Build(configure: o => o.SigningKeyPem = "").IsConfigured);
        Assert.False(Build(configure: o => o.ApiToken = " ").IsConfigured);
    }

    [Fact]
    public void PlaybackUrl_CarriesATokenTheAccountsPublicKeyVerifies()
    {
        var url = Build().CreatePlaybackUrl("input-or-video-id", TimeSpan.FromHours(6));

        Assert.StartsWith("https://customer-abc123.cloudflarestream.com/", url);
        Assert.EndsWith("/manifest/video.m3u8", url);
        var token = new Uri(url).Segments[1].TrimEnd('/');
        var parts = token.Split('.');
        Assert.Equal(3, parts.Length);

        Assert.True(_key.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.Decode(parts[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        using var header = JsonDocument.Parse(Base64Url.Decode(parts[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal("key-1", header.RootElement.GetProperty("kid").GetString());

        using var payload = JsonDocument.Parse(Base64Url.Decode(parts[1]));
        Assert.Equal("input-or-video-id", payload.RootElement.GetProperty("sub").GetString());
        Assert.Equal("key-1", payload.RootElement.GetProperty("kid").GetString());
        Assert.Equal(
            new DateTimeOffset(_clock.UtcNow.AddHours(6)).ToUnixTimeSeconds(),
            payload.RootElement.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void PlaybackUrl_NeverOutlivesTheProvidersOneDayLimit()
    {
        var url = Build().CreatePlaybackUrl("vid", TimeSpan.FromDays(7));

        using var payload = JsonDocument.Parse(Base64Url.Decode(new Uri(url).Segments[1].TrimEnd('/').Split('.')[1]));
        Assert.Equal(
            new DateTimeOffset(_clock.UtcNow.AddHours(24)).ToUnixTimeSeconds(),
            payload.RootElement.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void PlaybackUrl_AcceptsAPlainPem_AndAFullPlaybackHost()
    {
        var gateway = Build(configure: o =>
        {
            o.SigningKeyPem = _key.ExportRSAPrivateKeyPem();
            o.CustomerCode = "customer-abc123.cloudflarestream.com";
        });

        Assert.StartsWith("https://customer-abc123.cloudflarestream.com/", gateway.CreatePlaybackUrl("vid", TimeSpan.FromHours(1)));
    }

    [Fact]
    public void PlaybackUrl_WithAnUnusableKey_NamesTheSetting()
    {
        var gateway = Build(configure: o => o.SigningKeyPem = "not-a-key");

        var error = Assert.Throws<InvalidOperationException>(() => gateway.CreatePlaybackUrl("vid", TimeSpan.FromHours(1)));
        Assert.Contains("SigningKeyPem", error.Message);
    }

    [Fact]
    public async Task CreateInput_AsksForARecordedInput_PlayableOnlyWithSignedUrls()
    {
        var handler = new RecordingHandler(_ => Result("""{ "uid": "input-9" }"""));

        var inputId = await Build(handler).CreateInputAsync("muthabr-teacher");

        Assert.Equal("input-9", inputId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal((HttpMethod.Post, $"{Api}/live_inputs", "Bearer api-token"), (request.Method, request.Url, request.Auth));
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("muthabr-teacher", body.RootElement.GetProperty("meta").GetProperty("name").GetString());
        var recording = body.RootElement.GetProperty("recording");
        Assert.Equal("automatic", recording.GetProperty("mode").GetString());
        Assert.True(recording.GetProperty("requireSignedURLs").GetBoolean());
    }

    [Fact]
    public async Task GetIngest_ReturnsTheRtmpsServerAndKey()
    {
        var handler = new RecordingHandler(_ => Result(
            """{ "uid": "input-9", "rtmps": { "url": "rtmps://live.cloudflare.com:443/live/", "streamKey": "secret-key" } }"""));

        var ingest = await Build(handler).GetIngestAsync("input-9");

        Assert.Equal(("rtmps://live.cloudflare.com:443/live/", "secret-key"), (ingest.ServerUrl, ingest.StreamKey));
        Assert.Equal($"{Api}/live_inputs/input-9", handler.Requests.Single().Url);
    }

    [Fact]
    public async Task SetInputEnabled_KeepsTheInputsNameAndRecordingSettings()
    {
        var handler = new RecordingHandler(_ => Result("""{ "uid": "input-9", "meta": { "name": "muthabr-teacher" } }"""));

        await Build(handler).SetInputEnabledAsync("input-9", false);

        Assert.Equal(new[] { HttpMethod.Get, HttpMethod.Put }, handler.Requests.Select(r => r.Method));
        using var body = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.False(body.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal("muthabr-teacher", body.RootElement.GetProperty("meta").GetProperty("name").GetString());
        // An update that dropped these would silently stop recording the host's lessons.
        Assert.Equal("automatic", body.RootElement.GetProperty("recording").GetProperty("mode").GetString());
        Assert.True(body.RootElement.GetProperty("recording").GetProperty("requireSignedURLs").GetBoolean());
    }

    [Fact]
    public async Task ListRecordings_TellsOnAirFromFinished()
    {
        var handler = new RecordingHandler(_ => Result("""
            [
              { "uid": "live-1", "status": { "state": "live-inprogress" }, "duration": -1, "created": "2026-07-05T12:01:00.000000Z" },
              { "uid": "done-1", "status": { "state": "ready" }, "duration": 5400.5, "created": "2026-07-04T17:00:00.000000Z" },
              { "uid": "busy-1", "status": { "state": "inprogress" }, "duration": 0, "created": "2026-07-05T10:00:00.000000Z" }
            ]
            """));

        var recordings = await Build(handler).ListRecordingsAsync("input-9");

        Assert.Equal($"{Api}/live_inputs/input-9/videos", handler.Requests.Single().Url);
        Assert.Equal(3, recordings.Count);
        Assert.Equal(("live-1", false, true, 0d), (recordings[0].VideoId, recordings[0].IsReady, recordings[0].IsLive, recordings[0].DurationSeconds));
        Assert.Equal(new DateTime(2026, 7, 5, 12, 1, 0, DateTimeKind.Utc), recordings[0].CreatedUtc);
        Assert.Equal(("done-1", true, false, 5400.5), (recordings[1].VideoId, recordings[1].IsReady, recordings[1].IsLive, recordings[1].DurationSeconds));
        Assert.Equal((false, false), (recordings[2].IsReady, recordings[2].IsLive));
    }

    [Fact]
    public async Task ProtectVideo_TurnsOnSignedUrlsForTheRecording()
    {
        var handler = new RecordingHandler(_ => Result("""{ "uid": "vid-1", "requireSignedURLs": true }"""));

        await Build(handler).ProtectVideoAsync("vid-1");

        var request = handler.Requests.Single();
        Assert.Equal((HttpMethod.Post, $"{Api}/vid-1"), (request.Method, request.Url));
        using var body = JsonDocument.Parse(request.Body);
        Assert.True(body.RootElement.GetProperty("requireSignedURLs").GetBoolean());
    }

    [Fact]
    public async Task DeleteVideo_ThatIsAlreadyGone_IsNotAnError()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await Build(handler).DeleteVideoAsync("vid-1");

        Assert.Equal((HttpMethod.Delete, $"{Api}/vid-1"), (handler.Requests.Single().Method, handler.Requests.Single().Url));
    }

    [Fact]
    public async Task ARefusedCall_Throws_WithTheProvidersAnswer()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{ "success": false, "errors": [ { "code": 10000, "message": "Authentication error" } ] }""")
        });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Build(handler).CreateInputAsync("x"));
        Assert.Contains("403", error.Message);
        Assert.Contains("Authentication error", error.Message);
    }

    public void Dispose() => _key.Dispose();
}
