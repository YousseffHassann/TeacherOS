using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.WhatsApp;
using Xunit;

namespace TeacherOS.UnitTests;

public class WhatsAppSenderResolverTests
{
    private sealed class ThrowingFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("no HTTP in these tests");
    }

    private sealed class NoopOptOutStore : IWhatsAppOptOutStore
    {
        public Task<bool> IsOptedOutAsync(string i, string p, CancellationToken ct = default) => Task.FromResult(false);
        public Task RecordAsync(string i, string p, string s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private readonly FakeWhatsAppSender _defaultSender = new();
    private readonly NexusWaWhatsAppSender _nexusWa;
    private readonly WhatsAppSenderResolver _resolver;

    public WhatsAppSenderResolverTests()
    {
        _nexusWa = new NexusWaWhatsAppSender(
            new NexusWaClient(new ThrowingFactory(), Options.Create(new NexusWaOptions()),
                NullLogger<NexusWaClient>.Instance),
            new NoopOptOutStore(), NullLogger<NexusWaWhatsAppSender>.Instance);
        _resolver = new WhatsAppSenderResolver(_defaultSender, _nexusWa);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TenantWhatsAppGateway.WaPilot)]
    public void NullOrWaPilot_IsExactlyTheClassicPath(TenantWhatsAppGateway? gateway)
    {
        var route = _resolver.Resolve(gateway, "inst", "token", "nwa-ignored");

        Assert.Same(_defaultSender, route.Sender);
        Assert.Equal("inst", route.IdInstance);
        Assert.Equal("token", route.ApiToken);
        Assert.True(route.HasTenantInstance);
    }

    [Theory]
    [InlineData(null, "token")]
    [InlineData("inst", null)]
    [InlineData("  ", "token")]
    public void ClassicPath_NeedsBothCredentials_ForATenantInstance(string? id, string? token)
    {
        var route = _resolver.Resolve(null, id, token, null);

        Assert.False(route.HasTenantInstance);
        // The historical pre-check: no tenant instance, so only the server fallback counts.
        Assert.True(route.CanSend); // FakeWhatsAppSender.IsConfigured defaults to true
    }

    [Fact]
    public void NexusWa_UsesThePilotSender_OnInstanceIdAlone()
    {
        var route = _resolver.Resolve(TenantWhatsAppGateway.NexusWa, "wapilot-inst", "wapilot-token", "nwa-1");

        Assert.Same(_nexusWa, route.Sender);
        Assert.Equal("nwa-1", route.IdInstance);
        Assert.Null(route.ApiToken); // NexusWa auth is the server API key, not per-call
        Assert.True(route.HasTenantInstance);
    }

    [Fact]
    public void NexusWa_WithoutALinkedInstance_CannotSend()
    {
        var route = _resolver.Resolve(TenantWhatsAppGateway.NexusWa, "wapilot-inst", "wapilot-token", null);

        // No pilot server fallback either — the center simply has not linked yet.
        Assert.False(route.HasTenantInstance);
        Assert.False(route.CanSend);
    }

    [Fact]
    public async Task Route_SendAsync_PrefersTheTenantInstance()
    {
        var route = _resolver.Resolve(null, "inst", "token", null);

        Assert.True(await route.SendAsync("2010", "hi"));
        Assert.Equal(("2010", "hi"), Assert.Single(_defaultSender.Sent));
    }

    [Fact]
    public async Task Route_SendAsync_FallsBackToTheServerInstance_ThenToQuietFalse()
    {
        var route = _resolver.Resolve(null, null, null, null);
        Assert.True(await route.SendAsync("2010", "hi"));

        _defaultSender.IsConfigured = false;
        var offRoute = _resolver.Resolve(null, null, null, null);
        Assert.False(offRoute.CanSend);
        Assert.False(await offRoute.SendAsync("2010", "hi"));
    }
}
