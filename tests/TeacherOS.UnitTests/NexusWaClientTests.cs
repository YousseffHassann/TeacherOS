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
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(ct));
            return responses[Math.Min(_index++, responses.Length - 1)];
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

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task CreateInstance_WhenTheNameIsTaken_AndTheEngineStartsIt_AdoptsTheExistingInstance()
    {
        // An unlink deletes its instance only best-effort (NexusWa can refuse), so the next
        // connect for the same center can hit name_taken — and should reuse that instance
        // when the engine can still bring it up.
        var handler = new SequenceHandler(
            Json(HttpStatusCode.Conflict, """{"code":"instances.name_taken"}"""),
            Json(HttpStatusCode.OK,
                """[{"id":"other","name":"Muthabr","status":"Connected"},{"id":"inst-7","name":"nour-center","status":"Disconnected"}]"""),
            new HttpResponseMessage(HttpStatusCode.Accepted));
        var id = await Build(handler).CreateInstanceAsync("nour-center");

        Assert.Equal("inst-7", id);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.EndsWith("/v1/instances", handler.Requests[1].RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.EndsWith("/v1/instances/inst-7/start", handler.Requests[2].RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateInstance_WhenTheExistingInstanceIsDeadOnTheEngine_CreatesASuffixedOne()
    {
        // NexusWa's logout leaves the engine session gone and its start never re-creates it
        // (engine.unavailable / 500), so adopting would strand the teacher on a QR that
        // never comes. A fresh instance under a suffixed name is the way out.
        var handler = new SequenceHandler(
            Json(HttpStatusCode.Conflict, """{"code":"instances.name_taken"}"""),
            Json(HttpStatusCode.OK, """[{"id":"inst-7","name":"nour-center","status":"LoggedOut"}]"""),
            Json(HttpStatusCode.InternalServerError, """{"code":"engine.unavailable"}"""),
            Json(HttpStatusCode.Created, """{"id":"inst-8","status":"Created"}"""));
        var id = await Build(handler).CreateInstanceAsync("nour-center");

        Assert.Equal("inst-8", id);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Matches("\"name\":\"nour-center-\\d{12}\"", handler.Bodies[3]!);
    }

    [Fact]
    public async Task CreateInstance_WhenTheNameIsTaken_ButNoneMatches_FallsBackToASuffixedName()
    {
        var handler = new SequenceHandler(
            Json(HttpStatusCode.Conflict, """{"code":"instances.name_taken"}"""),
            Json(HttpStatusCode.OK, """[{"id":"other","name":"Muthabr"}]"""),
            Json(HttpStatusCode.Created, """{"id":"inst-9","status":"Created"}"""));

        Assert.Equal("inst-9", await Build(handler).CreateInstanceAsync("nour-center"));
        Assert.Equal(3, handler.Requests.Count); // no start attempt without a candidate
    }

    [Fact]
    public async Task CreateInstance_OtherRefusals_ReturnNull()
    {
        var handler = new SequenceHandler(Json(HttpStatusCode.Forbidden, """{"code":"instances.quota_exceeded"}"""));
        Assert.Null(await Build(handler).CreateInstanceAsync("nour-center"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DeleteInstance_SendsDeleteToTheInstancePath_AndReportsSuccess()
    {
        var handler = new SequenceHandler(new HttpResponseMessage(HttpStatusCode.NoContent));
        Assert.True(await Build(handler).DeleteInstanceAsync("inst-7"));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.EndsWith("/v1/instances/inst-7", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("nwa_live_key_secret", Assert.Single(request.Headers.GetValues("X-Api-Key")));
    }

    [Fact]
    public async Task DeleteInstance_WhenTheInstanceIsAlreadyGone_CountsAsSuccess()
    {
        // 404 is the outcome an unlink wanted: nothing left on the platform to clean up.
        var handler = new SequenceHandler(Json(HttpStatusCode.NotFound, """{"code":"instances.not_found"}"""));
        Assert.True(await Build(handler).DeleteInstanceAsync("inst-7"));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("elbiologist", "elbiologist-202609061503")]
    [InlineData("  padded  ", "padded-202609061503")]
    public void SuffixedName_AppendsAUtcMinuteStamp(string name, string expected) =>
        Assert.Equal(expected, NexusWaClient.SuffixedName(name, new DateTime(2026, 9, 6, 15, 3, 0, DateTimeKind.Utc)));

    [Fact]
    public void SuffixedName_StaysInsideNexusWasSixtyCharacterCap()
    {
        var suffixed = NexusWaClient.SuffixedName(new string('a', 70), new DateTime(2026, 9, 6, 15, 3, 0, DateTimeKind.Utc));
        Assert.Equal(60, suffixed.Length);
        Assert.EndsWith("-202609061503", suffixed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task State_WhenTheEngineRefusesToStart_ReportsUnavailable_NotAnEndlessQr()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"status":"LoggedOut","phone":"+201005550123"}"""),
            ("/start", HttpStatusCode.InternalServerError, """{"code":"engine.unavailable"}"""),
            ("/qr", HttpStatusCode.InternalServerError, """{"code":"engine.unavailable"}"""));
        var state = await Build(handler).GetInstanceStateAsync("inst-1");

        Assert.Equal("unavailable", state.State);
        Assert.Null(state.QrBase64);
        Assert.DoesNotContain(handler.Requests, r =>
            r.RequestUri!.AbsolutePath.EndsWith("/qr", StringComparison.Ordinal));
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
