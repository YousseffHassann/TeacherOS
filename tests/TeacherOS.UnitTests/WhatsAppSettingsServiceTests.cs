using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Tenancy;
using Xunit;

namespace TeacherOS.UnitTests;

public class WhatsAppSettingsServiceTests : IDisposable
{
    private sealed class FakeNexusWaGateway : INexusWaGateway
    {
        public bool IsConfigured { get; set; } = true;
        public string? NextInstanceId { get; set; } = "nwi-1";
        public List<string> Created { get; } = [];
        public List<string> Started { get; } = [];
        public List<string> LoggedOut { get; } = [];
        public List<string> Deleted { get; } = [];
        public bool DeleteSucceeds { get; set; } = true;
        public WhatsAppInstanceState State { get; set; } = new("notAuthorized", "UVI=", null);

        public Task<string?> CreateInstanceAsync(string name, CancellationToken ct = default)
        {
            Created.Add(name);
            return Task.FromResult(NextInstanceId);
        }

        public Task<bool> StartInstanceAsync(string instanceId, CancellationToken ct = default)
        {
            Started.Add(instanceId);
            return Task.FromResult(true);
        }

        public Task<WhatsAppInstanceState> GetInstanceStateAsync(string instanceId, CancellationToken ct = default) =>
            Task.FromResult(State);

        public Task<bool> LogoutInstanceAsync(string instanceId, CancellationToken ct = default)
        {
            LoggedOut.Add(instanceId);
            return Task.FromResult(true);
        }

        public Task<bool> DeleteInstanceAsync(string instanceId, CancellationToken ct = default)
        {
            Deleted.Add(instanceId);
            return Task.FromResult(DeleteSucceeds);
        }
    }

    private readonly TestDb _db;
    private readonly Tenant _tenant;
    private readonly FakeWhatsAppSender _whatsApp = new();
    private readonly FakeNexusWaGateway _nexusWa = new();
    private readonly WhatsAppSettingsService _service;

    public WhatsAppSettingsServiceTests()
    {
        _tenant = new Tenant { Name = "Nour Center", Slug = "nour-center" };
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenant.Id });
        _db.Context.Tenants.Add(_tenant);
        _db.Context.SaveChanges();

        _service = new WhatsAppSettingsService(_db.Repo<Tenant>(),
            new FakeCurrentUser { TenantId = _tenant.Id }, _whatsApp, _nexusWa, _db.UnitOfWork);
    }

    // --- classic (flag off) path: exactly the pre-pilot behaviour ---

    [Fact]
    public async Task FlagOff_Status_IsTheClassicWaPilotFlow()
    {
        var status = await _service.GetStatusAsync();

        Assert.False(status.Configured);
        Assert.Equal("notConfigured", status.State);
        Assert.Equal("wapilot", status.Provider);
        Assert.Empty(_nexusWa.Created); // the pilot gateway is never touched
    }

    [Fact]
    public async Task FlagOff_SaveStillRequiresBothCredentials()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SaveAsync(new SaveWhatsAppSettingsRequest("inst", " ")));

        var saved = await _service.SaveAsync(new SaveWhatsAppSettingsRequest(" inst ", " token "));
        Assert.True(saved.Configured);
        Assert.Equal("inst", _tenant.WhatsAppIdInstance); // trimmed
        Assert.Equal("token", _tenant.WhatsAppApiToken);
        Assert.Equal("wapilot", saved.Provider);
    }

    // --- NexusWa pilot (flag on) ---

    [Fact]
    public async Task FlagOn_Status_BeforeLinking_AsksToConnect()
    {
        _tenant.WhatsAppGateway = TenantWhatsAppGateway.NexusWa;
        var status = await _service.GetStatusAsync();

        Assert.False(status.Configured);
        Assert.Equal("notConfigured", status.State);
        Assert.Equal("nexuswa", status.Provider);
    }

    [Fact]
    public async Task FlagOn_Save_CreatesStartsAndPersistsTheInstance_Once()
    {
        _tenant.WhatsAppGateway = TenantWhatsAppGateway.NexusWa;

        var status = await _service.SaveAsync(new SaveWhatsAppSettingsRequest("", ""));

        Assert.Equal("nour-center", Assert.Single(_nexusWa.Created)); // named by the unique slug
        Assert.Equal("nwi-1", _tenant.NexusWaInstanceId);
        Assert.Equal("nwi-1", Assert.Single(_nexusWa.Started));
        Assert.True(status.Configured);
        Assert.Equal("notAuthorized", status.State);
        Assert.Equal("UVI=", status.QrBase64);
        Assert.Equal("nexuswa", status.Provider);

        // A second "connect" is a status refresh, not a second instance.
        await _service.SaveAsync(new SaveWhatsAppSettingsRequest("", ""));
        Assert.Single(_nexusWa.Created);
    }

    [Fact]
    public async Task FlagOn_Save_Refuses_WhenTheServerHasNoNexusWaConfig()
    {
        _tenant.WhatsAppGateway = TenantWhatsAppGateway.NexusWa;
        _nexusWa.IsConfigured = false;

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SaveAsync(new SaveWhatsAppSettingsRequest("", "")));
    }

    [Fact]
    public async Task FlagOn_Clear_DeletesTheInstance_ButNeverTouchesTheWaPilotColumns()
    {
        _tenant.WhatsAppGateway = TenantWhatsAppGateway.NexusWa;
        _tenant.NexusWaInstanceId = "nwi-1";
        _tenant.WhatsAppIdInstance = "classic-inst";
        _tenant.WhatsAppApiToken = "classic-token";
        _db.Context.SaveChanges();

        await _service.ClearAsync();

        // Deleted, not merely logged out: otherwise every reconnect leaves one more instance behind.
        Assert.Equal("nwi-1", Assert.Single(_nexusWa.Deleted));
        Assert.Empty(_nexusWa.LoggedOut);
        Assert.Null(_tenant.NexusWaInstanceId);
        // Flipping the flag back must restore the old link untouched.
        Assert.Equal("classic-inst", _tenant.WhatsAppIdInstance);
        Assert.Equal("classic-token", _tenant.WhatsAppApiToken);
    }

    [Fact]
    public async Task FlagOn_Clear_StillForgetsTheId_WhenThePlatformRefusesToDelete()
    {
        _tenant.WhatsAppGateway = TenantWhatsAppGateway.NexusWa;
        _tenant.NexusWaInstanceId = "nwi-1";
        _db.Context.SaveChanges();
        _nexusWa.DeleteSucceeds = false;

        await _service.ClearAsync();

        // Best-effort: the teacher is never stuck on a link the platform won't drop.
        Assert.Equal("nwi-1", Assert.Single(_nexusWa.Deleted));
        Assert.Null(_tenant.NexusWaInstanceId);
    }

    // --- the teacher's own gateway choice ---

    [Fact]
    public async Task Status_TellsTheScreen_WhetherTheQrOptionExistsOnThisServer()
    {
        Assert.True((await _service.GetStatusAsync()).NexusWaAvailable);

        _nexusWa.IsConfigured = false;
        Assert.False((await _service.GetStatusAsync()).NexusWaAvailable);
    }

    [Fact]
    public async Task SetGateway_NexusWa_Refuses_WhenTheServerHasNoNexusWaConfig()
    {
        _nexusWa.IsConfigured = false;

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SetGatewayAsync(TenantWhatsAppGateway.NexusWa));
        Assert.Null(_tenant.WhatsAppGateway);
    }

    [Fact]
    public async Task SetGateway_SwitchesTheProvider_AndKeepsBothLinksAcrossARoundTrip()
    {
        _tenant.WhatsAppIdInstance = "classic-inst";
        _tenant.WhatsAppApiToken = "classic-token";
        _db.Context.SaveChanges();

        var status = await _service.SetGatewayAsync(TenantWhatsAppGateway.NexusWa);
        Assert.Equal("nexuswa", status.Provider);
        Assert.False(status.Configured); // nothing linked on NexusWa yet — asks to connect

        // Link on NexusWa, then go back: the classic link is still there, untouched.
        await _service.SaveAsync(new SaveWhatsAppSettingsRequest("", ""));
        Assert.Equal("nwi-1", _tenant.NexusWaInstanceId);

        status = await _service.SetGatewayAsync(TenantWhatsAppGateway.WaPilot);
        Assert.Equal("wapilot", status.Provider);
        Assert.True(status.Configured);
        Assert.Equal("classic-inst", status.IdInstance);
        Assert.Equal("classic-token", _tenant.WhatsAppApiToken);
        Assert.Equal("nwi-1", _tenant.NexusWaInstanceId); // and the NexusWa link waits for a switch back
        Assert.Empty(_nexusWa.LoggedOut); // switching is not unlinking
        Assert.Empty(_nexusWa.Deleted);
    }

    public void Dispose() => _db.Dispose();
}
