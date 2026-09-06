using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.WhatsApp;
using Xunit;

namespace TeacherOS.UnitTests;

public class NexusWaClientTests
{
    private sealed class RoutingHandler(params (string PathEnds, HttpStatusCode Status, string Body)[] routes)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(ct));
            foreach (var route in routes)
                if (request.RequestUri!.AbsolutePath.EndsWith(route.PathEnds, StringComparison.Ordinal))
                    return new HttpResponseMessage(route.Status)
                    {
                        Content = new StringContent(route.Body, Encoding.UTF8, "application/json"),
                    };
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }
    }

    /// <summary>Replays canned responses in order, so a 429-then-202 sequence is expressible.</summary>
    private sealed class SequenceHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private int _index;
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(responses[Math.Min(_index++, responses.Length - 1)]);
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static NexusWaClient Build(HttpMessageHandler handler, NexusWaOptions? options = null) =>
        new(new StubFactory(new HttpClient(handler)),
            Options.Create(options ?? new NexusWaOptions
            {
                BaseUrl = "https://nexus.example.com",
                ApiKey = "nwa_live_key_secret",
            }),
            NullLogger<NexusWaClient>.Instance);

    [Fact]
    public async Task Send_PostsInstanceToAndText_WithApiKeyAndIdempotencyKey()
    {
        var handler = new RoutingHandler(("/v1/messages/text", HttpStatusCode.Accepted,
            """{"messageId":"m1","status":"Queued"}"""));
        var result = await Build(handler).SendTextAsync("inst-1", "+201005550123", "hello");

        Assert.True(result.Accepted);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("nwa_live_key_secret", Assert.Single(request.Headers.GetValues("X-Api-Key")));
        // Every POST carries an idempotency key so a retried request can never send twice.
        Assert.True(Guid.TryParse(Assert.Single(request.Headers.GetValues("Idempotency-Key")), out _));
        using var body = System.Text.Json.JsonDocument.Parse(handler.Bodies[0]!);
        Assert.Equal("inst-1", body.RootElement.GetProperty("instanceId").GetString());
        Assert.Equal("+201005550123", body.RootElement.GetProperty("to").GetString());
        Assert.Equal("hello", body.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Send_SurfacesTheErrorCode_SoRefusalsAreNotBlindRetried()
    {
        var handler = new RoutingHandler(("/v1/messages/text", HttpStatusCode.Forbidden,
            """{"code":"contacts.opted_out","message":"recipient opted out"}"""));
        var result = await Build(handler).SendTextAsync("inst-1", "+2010", "x");

        Assert.False(result.Accepted);
        Assert.Equal("contacts.opted_out", result.ErrorCode);
        // A 403 is terminal: exactly one request, no retry.
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Send_Honours429RetryAfter_ReplayingTheSameIdempotencyKey()
    {
        var tooMany = new HttpResponseMessage((HttpStatusCode)429)
        {
            Content = new StringContent("""{"code":"rate.limited"}""", Encoding.UTF8, "application/json"),
        };
        tooMany.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
        var accepted = new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Content = new StringContent("""{"messageId":"m1","status":"Queued"}""", Encoding.UTF8, "application/json"),
        };
        var handler = new SequenceHandler(tooMany, accepted);

        var result = await Build(handler).SendTextAsync("inst-1", "+2010", "x");

        Assert.True(result.Accepted);
        Assert.Equal(2, handler.Requests.Count);
        // Same key on the retry: NexusWa replays the original outcome instead of sending twice.
        Assert.Equal(
            handler.Requests[0].Headers.GetValues("Idempotency-Key").Single(),
            handler.Requests[1].Headers.GetValues("Idempotency-Key").Single());
    }

    [Fact]
    public async Task Send_GivesUp_When429CarriesNoRetryAfter()
    {
        var handler = new RoutingHandler(("/v1/messages/text", (HttpStatusCode)429, "{}"));
        var result = await Build(handler).SendTextAsync("inst-1", "+2010", "x");

        Assert.False(result.Accepted);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Send_Unconfigured_MakesNoCall()
    {
        var handler = new RoutingHandler();
        var result = await Build(handler, new NexusWaOptions()).SendTextAsync("inst-1", "+2010", "x");

        Assert.False(result.Accepted);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task State_MapsConnectedToAuthorized_WithoutCostingAQrRoundTrip()
    {
        var handler = new RoutingHandler(("/status", HttpStatusCode.OK,
            """{"status":"Connected","phone":"+201005550123"}"""));
        var state = await Build(handler).GetInstanceStateAsync("inst-1");

        Assert.Equal("authorized", state.State);
        Assert.Equal("201005550123", state.Phone);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task State_StartsACreatedInstance_SoTheQrCanAppear()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"status":"Created"}"""),
            ("/start", HttpStatusCode.Accepted, "{}"),
            ("/qr", HttpStatusCode.OK, """{"qrBase64":"data:image/png;base64,QUJD","expiresAt":"2026-08-06T12:00:45Z"}"""));
        var state = await Build(handler).GetInstanceStateAsync("inst-1");

        Assert.Equal("notAuthorized", state.State);
        // The data-URI prefix is stripped server-side; the settings screen adds its own.
        Assert.Equal("QUJD", state.QrBase64);
        Assert.Contains(handler.Requests, r =>
            r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath.EndsWith("/start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task State_QrNotReadyYet_ReturnsNullQr_SoTheScreenKeepsPolling()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"status":"Starting"}"""),
            ("/qr", HttpStatusCode.Conflict, """{"code":"instance.no_qr"}"""));
        var state = await Build(handler).GetInstanceStateAsync("inst-1");

        Assert.Equal("notAuthorized", state.State);
        Assert.Null(state.QrBase64);
        // "Starting" is already running: no start call, just status + qr.
        Assert.DoesNotContain(handler.Requests, r =>
            r.RequestUri!.AbsolutePath.EndsWith("/start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateInstance_PostsTheName_AndReturnsTheId()
    {
        var handler = new RoutingHandler(("/v1/instances", HttpStatusCode.Created,
            """{"id":"inst-42","status":"Created"}"""));
        var id = await Build(handler).CreateInstanceAsync("nour-center");

        Assert.Equal("inst-42", id);
        var request = Assert.Single(handler.Requests);
        Assert.Single(request.Headers.GetValues("Idempotency-Key"));
        Assert.Contains("\"name\":\"nour-center\"", handler.Bodies[0]);
    }

    [Fact]
    public async Task CreateInstance_WhenTheNameIsTaken_AdoptsTheExistingInstance()
    {
        // An unlinked instance is only logged out on NexusWa, never deleted, so the next
        // connect for the same center hits name_taken — and must reuse that instance.
        var handler = new SequenceHandler(
            new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("""{"code":"instances.name_taken"}""", Encoding.UTF8, "application/json"),
            },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[{"id":"other","name":"Muthabr","status":"Connected"},{"id":"inst-7","name":"nour-center","status":"Disconnected"}]""",
                    Encoding.UTF8, "application/json"),
            });
        var id = await Build(handler).CreateInstanceAsync("nour-center");

        Assert.Equal("inst-7", id);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.EndsWith("/v1/instances", handler.Requests[1].RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateInstance_WhenTheNameIsTaken_ButNoneMatches_ReturnsNull()
    {
        var handler = new SequenceHandler(
            new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("""{"code":"instances.name_taken"}""", Encoding.UTF8, "application/json"),
            },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"id":"other","name":"Muthabr"}]""", Encoding.UTF8, "application/json"),
            });

        Assert.Null(await Build(handler).CreateInstanceAsync("nour-center"));
    }

    [Theory]
    [InlineData("Connected", "authorized")]
    [InlineData("connected", "authorized")]
    [InlineData("Created", "notAuthorized")]
    [InlineData("Connecting", "notAuthorized")]
    [InlineData("QrPending", "notAuthorized")]
    [InlineData("Disconnected", "notAuthorized")]
    [InlineData("LoggedOut", "notAuthorized")]
    [InlineData("WaitingForQrScan", "notAuthorized")]
    [InlineData("Failed", "failed")]
    [InlineData(null, "unknown")]
    [InlineData("", "unknown")]
    public void MapState_CoversKnownStates_AndPassesUnknownOnesThrough(string? status, string expected) =>
        Assert.Equal(expected, NexusWaClient.MapState(status));

    [Theory]
    [InlineData("data:image/png;base64,QUJD", "QUJD")]
    [InlineData("QUJD", "QUJD")]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    public void StripDataUri_KeepsOnlyTheBase64(string? qr, string? expected) =>
        Assert.Equal(expected, NexusWaClient.StripDataUri(qr));

    [Theory]
    [InlineData("""{"code":"quota.exceeded"}""", "quota.exceeded")]
    [InlineData("""{"error":{"code":"tenant.suspended"}}""", "tenant.suspended")]
    [InlineData("""{"message":"nope"}""", null)]
    [InlineData("not json at all", null)]
    public void ErrorCode_ReadsRootOrNestedCode(string body, string? expected) =>
        Assert.Equal(expected, NexusWaClient.ErrorCode(body));
}
