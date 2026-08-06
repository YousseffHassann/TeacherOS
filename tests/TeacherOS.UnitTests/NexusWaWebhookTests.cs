using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Notifications;
using TeacherOS.Infrastructure.Notifications;
using TeacherOS.Infrastructure.WhatsApp;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// Builds signed NexusWa webhook fixtures. The signature is derived here independently of
/// the production helper (raw HMAC over timestamp + "." + body), so a drift in either
/// side's notion of the signed payload fails a test instead of silently agreeing.
/// </summary>
internal static class NexusWaTestData
{
    public const string Secret = "whsec_test_0123456789ABCDEF";

    public static string Envelope(
        string id = "evt_1", string @event = "message.delivered",
        string? instanceId = "inst-1", string? to = null, string? failureReason = null)
    {
        var data = new Dictionary<string, string?>();
        if (instanceId is not null) data["instanceId"] = instanceId;
        if (to is not null) data["to"] = to;
        if (failureReason is not null) data["failureReason"] = failureReason;
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            id, @event, createdAt = "2026-07-05T12:00:00Z", tenantId = "tn_1", data,
        });
    }

    public static string Sign(string timestamp, string body, string secret = Secret) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes(timestamp + "." + body))).ToLowerInvariant();
}

public class NexusWaSignatureTests
{
    private const string Body = """{"id":"evt_1","event":"message.delivered"}""";
    private const string Timestamp = "1783123200";

    [Fact]
    public void Verify_AcceptsAnIndependentlyComputedSignature() =>
        Assert.True(NexusWaSignature.Verify(
            NexusWaTestData.Sign(Timestamp, Body), Timestamp, Body, NexusWaTestData.Secret));

    [Fact]
    public void Verify_RejectsTamperedSignature_AndWrongSecret()
    {
        var good = NexusWaTestData.Sign(Timestamp, Body);
        var flipped = string.Concat("sha256=", good[7] == '0' ? '1' : '0', good[8..]);

        Assert.False(NexusWaSignature.Verify(flipped, Timestamp, Body, NexusWaTestData.Secret));
        Assert.False(NexusWaSignature.Verify(good, Timestamp, Body, "whsec_other"));
        Assert.False(NexusWaSignature.Verify(good, "1783123201", Body, NexusWaTestData.Secret));
        Assert.False(NexusWaSignature.Verify(good, Timestamp, Body + " ", NexusWaTestData.Secret));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("deadbeef")]           // missing sha256= prefix
    [InlineData("sha256=not-hex-zz")]
    public void Verify_RejectsGarbageHeaders(string? header) =>
        Assert.False(NexusWaSignature.Verify(header, Timestamp, Body, NexusWaTestData.Secret));

    [Fact]
    public void Verify_FailsClosed_WhenNoSecretIsConfigured() =>
        Assert.False(NexusWaSignature.Verify(
            NexusWaTestData.Sign(Timestamp, Body, ""), Timestamp, Body, ""));

    [Theory]
    [InlineData(0, true)]
    [InlineData(299, true)]
    [InlineData(-299, true)]
    [InlineData(301, false)]
    [InlineData(-301, false)]
    public void Timestamps_AreFreshWithinFiveMinutes_EitherDirection(int skewSeconds, bool fresh)
    {
        var now = new DateTime(2026, 7, 5, 12, 0, 0, DateTimeKind.Utc);
        var stamp = new DateTimeOffset(now).AddSeconds(-skewSeconds).ToUnixTimeSeconds().ToString();
        Assert.Equal(fresh, NexusWaSignature.IsTimestampFresh(stamp, now));
    }

    [Fact]
    public void NonNumericTimestamp_IsNeverFresh() =>
        Assert.False(NexusWaSignature.IsTimestampFresh("yesterday", DateTime.UtcNow));
}

public class NexusWaWebhookServiceTests : IDisposable
{
    private sealed class FakeOptOutStore : IWhatsAppOptOutStore
    {
        public List<(string Instance, string Phone, string Source)> Recorded { get; } = [];
        public Task<bool> IsOptedOutAsync(string i, string p, CancellationToken ct = default) => Task.FromResult(false);
        public Task RecordAsync(string i, string p, string s, CancellationToken ct = default)
        {
            Recorded.Add((i, p, s));
            return Task.CompletedTask;
        }
    }

    private readonly TestDb _db = new();
    private readonly FakeClock _clock = new();
    private readonly FakeOptOutStore _optOuts = new();
    private readonly NexusWaWebhookService _service;

    public NexusWaWebhookServiceTests()
    {
        _service = new NexusWaWebhookService(_db.Context,
            Options.Create(new NexusWaOptions { WebhookSecret = NexusWaTestData.Secret }),
            _optOuts, _clock, NullLogger<NexusWaWebhookService>.Instance);
    }

    private string Now() => new DateTimeOffset(_clock.UtcNow).ToUnixTimeSeconds().ToString();

    private Task<NexusWaWebhookResult> Deliver(string body, string? timestamp = null, string? signature = null)
    {
        timestamp ??= Now();
        return _service.ProcessAsync(body, signature ?? NexusWaTestData.Sign(timestamp, body), timestamp);
    }

    [Fact]
    public async Task ValidDelivery_IsPersisted_AndProcessed()
    {
        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(NexusWaTestData.Envelope()));
        var row = Assert.Single(_db.Context.NexusWaWebhookEvents);
        Assert.Equal("evt_1", row.EventId);
        Assert.Equal("message.delivered", row.Event);
        Assert.Equal(64, row.PayloadHash.Length); // the hash, never the payload
    }

    [Fact]
    public async Task RedeliveredEnvelope_IsDeduplicatedOnItsId()
    {
        var body = NexusWaTestData.Envelope();
        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(body));
        Assert.Equal(NexusWaWebhookResult.Duplicate, await Deliver(body));
        Assert.Single(_db.Context.NexusWaWebhookEvents);
    }

    [Fact]
    public async Task BadSignature_IsRejected_BeforeAnythingIsRead()
    {
        var body = NexusWaTestData.Envelope();
        var result = await Deliver(body, signature: NexusWaTestData.Sign(Now(), body, "whsec_wrong"));

        Assert.Equal(NexusWaWebhookResult.SignatureInvalid, result);
        Assert.Empty(_db.Context.NexusWaWebhookEvents);
    }

    [Fact]
    public async Task NoConfiguredSecret_RejectsEverything()
    {
        var bare = new NexusWaWebhookService(_db.Context,
            Options.Create(new NexusWaOptions()), _optOuts, _clock,
            NullLogger<NexusWaWebhookService>.Instance);
        var body = NexusWaTestData.Envelope();
        var timestamp = Now();

        Assert.Equal(NexusWaWebhookResult.SignatureInvalid,
            await bare.ProcessAsync(body, NexusWaTestData.Sign(timestamp, body, ""), timestamp));
    }

    [Fact]
    public async Task StaleTimestamp_IsRejected_EvenWithAValidSignature()
    {
        var body = NexusWaTestData.Envelope();
        var stale = new DateTimeOffset(_clock.UtcNow).AddSeconds(-301).ToUnixTimeSeconds().ToString();

        Assert.Equal(NexusWaWebhookResult.StaleTimestamp,
            await _service.ProcessAsync(body, NexusWaTestData.Sign(stale, body), stale));
    }

    [Fact]
    public async Task AuthenticGarbage_IsMalformed_NotRetriable()
    {
        Assert.Equal(NexusWaWebhookResult.Malformed, await Deliver("not json"));
        Assert.Equal(NexusWaWebhookResult.Malformed,
            await Deliver("""{"event":"message.delivered"}""")); // no envelope id
    }

    [Fact]
    public async Task MessageFailedForOptOut_MirrorsTheOptOut()
    {
        var body = NexusWaTestData.Envelope(id: "evt_9", @event: "message.failed",
            to: "+201005550123", failureReason: "contacts.opted_out");

        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(body));
        Assert.Equal(("inst-1", "201005550123", "webhook"), Assert.Single(_optOuts.Recorded));
    }

    [Fact]
    public async Task OtherFailuresAndInboundMessages_AreObservabilityOnly()
    {
        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(NexusWaTestData.Envelope(
            id: "evt_2", @event: "message.failed", to: "+2010", failureReason: "network")));
        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(NexusWaTestData.Envelope(
            id: "evt_3", @event: "message.received")));
        Assert.Equal(NexusWaWebhookResult.Processed, await Deliver(NexusWaTestData.Envelope(
            id: "evt_4", @event: "instance.disconnected")));
        Assert.Empty(_optOuts.Recorded);
    }

    public void Dispose() => _db.Dispose();
}
