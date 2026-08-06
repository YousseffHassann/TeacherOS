using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.WhatsApp;
using Xunit;

namespace TeacherOS.UnitTests;

public class NexusWaWhatsAppSenderTests
{
    private sealed class RoutingHandler(params (string PathEnds, HttpStatusCode Status, string Body)[] routes)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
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

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class FakeOptOutStore : IWhatsAppOptOutStore
    {
        public HashSet<string> OptedOut { get; } = [];
        public List<(string Instance, string Phone, string Source)> Recorded { get; } = [];

        public Task<bool> IsOptedOutAsync(string instanceId, string phoneDigits, CancellationToken ct = default) =>
            Task.FromResult(OptedOut.Contains(phoneDigits));

        public Task RecordAsync(string instanceId, string phoneDigits, string source, CancellationToken ct = default)
        {
            Recorded.Add((instanceId, phoneDigits, source));
            return Task.CompletedTask;
        }
    }

    private static (NexusWaWhatsAppSender Sender, RoutingHandler Handler, FakeOptOutStore OptOuts) Build(
        params (string PathEnds, HttpStatusCode Status, string Body)[] routes)
    {
        var handler = new RoutingHandler(routes);
        var client = new NexusWaClient(
            new StubFactory(new HttpClient(handler)),
            Options.Create(new NexusWaOptions { BaseUrl = "https://nexus.example.com", ApiKey = "k" }),
            NullLogger<NexusWaClient>.Instance);
        var optOuts = new FakeOptOutStore();
        return (new NexusWaWhatsAppSender(client, optOuts, NullLogger<NexusWaWhatsAppSender>.Instance),
            handler, optOuts);
    }

    [Fact]
    public async Task Send_ReturnsTrue_OnAccepted_AndPrependsPlus()
    {
        var (sender, handler, _) = Build(("/v1/messages/text", HttpStatusCode.Accepted,
            """{"messageId":"m1","status":"Queued"}"""));

        Assert.True(await sender.SendAsync("inst-1", "ignored-token", "201005550123", "hi"));
        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(handler.Bodies)!);
        // Call sites pass bare digits; NexusWa wants E.164.
        Assert.Equal("+201005550123", body.RootElement.GetProperty("to").GetString());
    }

    [Fact]
    public async Task Send_SkipsWithoutCalling_WhenAlreadyOptedOut()
    {
        var (sender, handler, optOuts) = Build();
        optOuts.OptedOut.Add("201005550123");

        Assert.False(await sender.SendAsync("inst-1", "", "201005550123", "hi"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Send_RecordsTheOptOut_AndNeverRetries_OnOptedOutRefusal()
    {
        var (sender, handler, optOuts) = Build(("/v1/messages/text", HttpStatusCode.Forbidden,
            """{"code":"contacts.opted_out"}"""));

        Assert.False(await sender.SendAsync("inst-1", "", "201005550123", "hi"));
        Assert.Single(handler.Requests); // terminal: exactly one attempt
        Assert.Equal(("inst-1", "201005550123", "send"), Assert.Single(optOuts.Recorded));
    }

    [Theory]
    [InlineData("quota.exceeded")]
    [InlineData("tenant.suspended")]
    [InlineData("instance.not_connected")]
    public async Task Send_ReturnsFalseWithoutRetryOrOptOut_OnPlatformRefusals(string code)
    {
        var (sender, handler, optOuts) = Build(("/v1/messages/text", HttpStatusCode.Forbidden,
            $$"""{"code":"{{code}}"}"""));

        Assert.False(await sender.SendAsync("inst-1", "", "2010", "hi"));
        Assert.Single(handler.Requests);
        Assert.Empty(optOuts.Recorded);
    }

    [Fact]
    public async Task ServerFallbackPath_IsDeliberatelyOff()
    {
        var (sender, handler, _) = Build();

        // No server-level NexusWa instance in the pilot: only flagged centers with their
        // own linked instance send through it.
        Assert.False(sender.IsConfigured);
        Assert.False(await sender.SendAsync("2010", "hi"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task State_DelegatesToTheClient_IgnoringThePerCallToken()
    {
        var (sender, _, _) = Build(("/status", HttpStatusCode.OK, """{"status":"Connected"}"""));
        var state = await sender.GetInstanceStateAsync("inst-1", "ignored-token");

        Assert.Equal("authorized", state.State);
    }
}
