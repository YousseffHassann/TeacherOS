using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.WhatsApp;
using Xunit;

namespace TeacherOS.UnitTests;

public class WaPilotWhatsAppSenderTests
{
    /// <summary>Answers per URL suffix so the status→QR sequence can be exercised in one call.</summary>
    private sealed class RoutingHandler(params (string PathEnds, HttpStatusCode Status, string Body)[] routes)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(ct));

            var path = request.RequestUri!.AbsolutePath;
            var route = routes.FirstOrDefault(r => path.EndsWith(r.PathEnds, StringComparison.Ordinal));
            return route.PathEnds is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
                : new HttpResponseMessage(route.Status)
                {
                    Content = new StringContent(route.Body, Encoding.UTF8, "application/json"),
                };
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static WaPilotWhatsAppSender Build(RoutingHandler handler, WhatsAppOptions? options = null) =>
        new(new StubFactory(new HttpClient(handler)), Options.Create(options ?? new WhatsAppOptions()),
            NullLogger<WaPilotWhatsAppSender>.Instance);

    [Fact]
    public async Task Send_PostsChatIdAndText_WithTokenHeader()
    {
        var handler = new RoutingHandler(("/send-message", HttpStatusCode.OK, """{"success":true,"message_id":"abc"}"""));
        var sender = Build(handler);

        Assert.True(await sender.SendAsync("sales_1", "tok-123", "201001234567", "Hello"));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.wapilot.net/api/v2/sales_1/send-message", request.RequestUri!.ToString());
        Assert.Equal("tok-123", Assert.Single(request.Headers.GetValues("token")));
        Assert.Contains("\"chat_id\":\"201001234567@c.us\"", handler.Bodies[0]);
        Assert.Contains("\"text\":\"Hello\"", handler.Bodies[0]);
    }

    [Fact]
    public async Task Send_ReturnsFalse_OnRejection()
    {
        var handler = new RoutingHandler(
            ("/send-message", HttpStatusCode.UnprocessableEntity, """{"success":false,"message":"bad chat_id"}"""));

        Assert.False(await Build(handler).SendAsync("sales_1", "tok", "201001234567", "Hello"));
    }

    [Fact]
    public async Task Send_ReturnsFalse_When200BodySaysFailure()
    {
        var handler = new RoutingHandler(("/send-message", HttpStatusCode.OK, """{"success":false}"""));

        Assert.False(await Build(handler).SendAsync("sales_1", "tok", "201001234567", "Hello"));
    }

    [Fact]
    public async Task Send_UsesConfiguredBaseUrl_WithoutDoublingSlash()
    {
        var handler = new RoutingHandler(("/send-message", HttpStatusCode.OK, """{"success":true}"""));
        var sender = Build(handler, new WhatsAppOptions { BaseUrl = "https://wa.example.com/api/" });

        await sender.SendAsync("sales_1", "tok", "201001234567", "Hello");

        Assert.Equal("https://wa.example.com/api/v2/sales_1/send-message", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Send_IsBestEffort_WhenGatewayIsUnreachable()
    {
        var sender = new WaPilotWhatsAppSender(
            new StubFactory(new HttpClient(new ThrowingHandler())),
            Options.Create(new WhatsAppOptions()),
            NullLogger<WaPilotWhatsAppSender>.Instance);

        Assert.False(await sender.SendAsync("sales_1", "tok", "201001234567", "Hello"));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("no route to host");
    }

    [Fact]
    public async Task Send_WithoutFallbackInstance_DoesNotCallGateway()
    {
        var handler = new RoutingHandler(("/send-message", HttpStatusCode.OK, """{"success":true}"""));
        var sender = Build(handler);

        Assert.False(sender.IsConfigured);
        Assert.False(await sender.SendAsync("201001234567", "Hello"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task State_MapsWorkingToAuthorized_AndKeepsTheNumber()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"success":true,"status":"WORKING","me_id":"201001234567:12@c.us"}"""));

        var state = await Build(handler).GetInstanceStateAsync("sales_1", "tok");

        Assert.Equal("authorized", state.State);
        Assert.Equal("201001234567", state.Phone);
        Assert.Null(state.QrBase64);
        // An authorized session must not cost a QR round-trip.
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task State_MapsScanQrCode_AndStripsTheDataUriPrefix()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"success":true,"status":"SCAN_QR_CODE"}"""),
            ("/qr-code", HttpStatusCode.OK, """{"success":true,"qr":"data:image/png;base64,iVBORw0KGgo="}"""));

        var state = await Build(handler).GetInstanceStateAsync("sales_1", "tok");

        Assert.Equal("notAuthorized", state.State);
        // Account settings prepends its own "data:image/png;base64," prefix.
        Assert.Equal("iVBORw0KGgo=", state.QrBase64);
    }

    [Fact]
    public async Task State_StartsAStoppedInstance_SoTheQrCanAppear()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"success":true,"status":"STOPPED"}"""),
            ("/start", HttpStatusCode.OK, """{"success":true}"""),
            ("/qr-code", HttpStatusCode.OK, """{"success":true,"qr":"data:image/png;base64,QR=="}"""));

        var state = await Build(handler).GetInstanceStateAsync("sales_1", "tok");

        Assert.Equal("notAuthorized", state.State);
        Assert.Equal("QR==", state.QrBase64);
        Assert.Contains(handler.Requests, r =>
            r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath.EndsWith("/start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task State_SurvivesAMissingQr()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.OK, """{"success":true,"status":"SCAN_QR_CODE"}"""),
            ("/qr-code", HttpStatusCode.Conflict, """{"success":false,"message":"verification required"}"""));

        var state = await Build(handler).GetInstanceStateAsync("sales_1", "tok");

        Assert.Equal("notAuthorized", state.State);
        Assert.Null(state.QrBase64);
    }

    [Fact]
    public async Task State_ReportsUnauthorized_OnABadToken()
    {
        var handler = new RoutingHandler(
            ("/status", HttpStatusCode.Unauthorized, """{"success":false,"code":"TOKEN_MISSING"}"""));

        Assert.Equal("unauthorized", (await Build(handler).GetInstanceStateAsync("sales_1", "nope")).State);
    }

    [Theory]
    [InlineData("FAILED", "failed")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void MapState_PassesUnknownStatesThrough(string? status, string expected) =>
        Assert.Equal(expected, WaPilotWhatsAppSender.MapState(status));

    [Theory]
    [InlineData("201001234567@c.us", "201001234567")]
    [InlineData("201001234567:12@c.us", "201001234567")]
    [InlineData("+201001234567@c.us", "201001234567")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void PhoneFromMeId_KeepsOnlyTheNumber(string? meId, string? expected) =>
        Assert.Equal(expected, WaPilotWhatsAppSender.PhoneFromMeId(meId));

    [Theory]
    [InlineData("data:image/png;base64,AAA=", "AAA=")]
    [InlineData("AAA=", "AAA=")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void StripDataUri_LeavesBareBase64(string? qr, string? expected) =>
        Assert.Equal(expected, WaPilotWhatsAppSender.StripDataUri(qr));
}
