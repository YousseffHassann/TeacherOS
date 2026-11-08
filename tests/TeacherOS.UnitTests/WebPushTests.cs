using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Messaging;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Infrastructure.Notifications;
using TeacherOS.Infrastructure.WebPush;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Shapes a real browser would post: a 65-byte P-256 point and a 16-byte secret.</summary>
internal static class PushTestData
{
    public const string ChromeEndpoint = "https://fcm.googleapis.com/fcm/send/device-one";
    public const string SafariEndpoint = "https://web.push.apple.com/QGdevice-two";

    public static readonly PushSubscriptionKeys Keys = new(
        Base64Url.EncodeToString(Enumerable.Range(0, 65).Select(i => (byte)(i == 0 ? 4 : i)).ToArray()),
        Base64Url.EncodeToString(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray()));
}

public class PushSubscriptionServiceTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly FakeCurrentUser _user = new();
    private readonly FakeClock _clock = new();
    private readonly FakeWebPushSender _sender = new();
    private readonly PushSubscriptionService _service;

    public PushSubscriptionServiceTests()
    {
        _service = new PushSubscriptionService(
            _db.Repo<PushSubscription>(), _sender, _db.UnitOfWork, _user, _clock,
            new PushSubscribeRequestValidator());
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Subscribe_StoresTheDeviceForTheSignedInUser()
    {
        await _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, PushTestData.Keys));

        var row = Assert.Single(await _db.Context.PushSubscriptions.ToListAsync());
        Assert.Equal(_user.UserId, row.UserId);
        Assert.Equal(PushTestData.ChromeEndpoint, row.Endpoint);
        Assert.Equal(PushSubscriptionService.HashEndpoint(PushTestData.ChromeEndpoint), row.EndpointHash);
        Assert.Equal(PushTestData.Keys.P256dh, row.P256dh);
        Assert.Equal(_clock.UtcNow, row.CreatedAtUtc);
    }

    [Fact]
    public async Task Subscribe_SameDeviceAgain_IsIdempotent()
    {
        var request = new PushSubscribeRequest(PushTestData.ChromeEndpoint, PushTestData.Keys);
        await _service.SubscribeAsync(request);
        await _service.SubscribeAsync(request);

        Assert.Single(await _db.Context.PushSubscriptions.ToListAsync());
    }

    [Fact]
    public async Task Subscribe_AnotherPersonOnTheSameDevice_TakesItOver()
    {
        // A shared family phone: the parent signs out, the student signs in.
        await _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, PushTestData.Keys));
        var nextUser = Guid.NewGuid();
        _user.UserId = nextUser;
        await _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, PushTestData.Keys));

        var row = Assert.Single(await _db.Context.PushSubscriptions.ToListAsync());
        Assert.Equal(nextUser, row.UserId);
    }

    [Theory]
    [InlineData("https://attacker.example/collect")]            // not a push service
    [InlineData("https://fcm.googleapis.com.attacker.example/x")] // look-alike host
    [InlineData("http://fcm.googleapis.com/fcm/send/x")]         // not https
    [InlineData("http://localhost:5080/api/v1/internal")]
    [InlineData("not a url")]
    [InlineData("")]
    public async Task Subscribe_RejectsEndpointsThatAreNotABrowserPushService(string endpoint)
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.SubscribeAsync(new PushSubscribeRequest(endpoint, PushTestData.Keys)));
        Assert.Empty(await _db.Context.PushSubscriptions.ToListAsync());
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://web.push.apple.com/abc")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc")]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc")]
    public async Task Subscribe_AcceptsEveryMainstreamBrowsersPushService(string endpoint)
    {
        await _service.SubscribeAsync(new PushSubscribeRequest(endpoint, PushTestData.Keys));
        Assert.Single(await _db.Context.PushSubscriptions.ToListAsync());
    }

    [Fact]
    public async Task Subscribe_RejectsKeysThatCannotBeEncryptedTo()
    {
        var shortKey = new PushSubscriptionKeys("AAAA", PushTestData.Keys.Auth);
        var shortAuth = new PushSubscriptionKeys(PushTestData.Keys.P256dh, "AAAA");

        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, shortKey)));
        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, shortAuth)));
    }

    [Fact]
    public async Task Subscribe_BeyondTheDeviceCap_DropsTheOldestDevice()
    {
        for (var i = 0; i < PushSubscriptionService.MaxDevicesPerUser + 1; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await _service.SubscribeAsync(new PushSubscribeRequest(
                $"https://fcm.googleapis.com/fcm/send/device-{i}", PushTestData.Keys));
        }

        var endpoints = await _db.Context.PushSubscriptions.Select(s => s.Endpoint).ToListAsync();
        Assert.Equal(PushSubscriptionService.MaxDevicesPerUser, endpoints.Count);
        Assert.DoesNotContain("https://fcm.googleapis.com/fcm/send/device-0", endpoints);
        Assert.Contains($"https://fcm.googleapis.com/fcm/send/device-{PushSubscriptionService.MaxDevicesPerUser}", endpoints);
    }

    [Fact]
    public async Task Unsubscribe_RemovesTheDevice_WithNoSignedInUser()
    {
        await _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.ChromeEndpoint, PushTestData.Keys));
        await _service.SubscribeAsync(new PushSubscribeRequest(PushTestData.SafariEndpoint, PushTestData.Keys));

        // Sign-out: the session is already gone by the time this is called.
        _user.UserId = null;
        _user.IsAuthenticated = false;
        await _service.UnsubscribeAsync(new PushUnsubscribeRequest(PushTestData.ChromeEndpoint));

        var row = Assert.Single(await _db.Context.PushSubscriptions.ToListAsync());
        Assert.Equal(PushTestData.SafariEndpoint, row.Endpoint);
    }

    [Fact]
    public async Task Unsubscribe_UnknownEndpoint_IsANoOp()
    {
        await _service.UnsubscribeAsync(new PushUnsubscribeRequest("https://fcm.googleapis.com/fcm/send/never-seen"));
        await _service.UnsubscribeAsync(new PushUnsubscribeRequest(""));
    }

    [Fact]
    public void GetConfig_ReportsWhetherTheServerCanPush()
    {
        Assert.Equal(new PushConfigDto(true, "test-vapid-public-key"), _service.GetConfig());

        _sender.IsConfigured = false;
        Assert.Equal(new PushConfigDto(false, null), _service.GetConfig());
    }
}

public class WebPushDeliveryTests : IDisposable
{
    private static readonly Guid TenantId = Guid.NewGuid();
    // Deliveries run inside the recipients' center, as BackgroundWebPush scopes them.
    private readonly TestDb _db = new(new FakeTenantProvider { TenantId = TenantId });
    private readonly FakeWebPushSender _sender = new();
    private readonly WebPushDelivery _delivery;
    private readonly WebPushMessage _push = new(
        TenantId, "AbsenceAlert", "absence-1", "Absence alert", "Omar was marked absent.", "/inbox");

    public WebPushDeliveryTests()
    {
        var badges = new AppBadgeCounter(
            _db.Repo<NotificationRecipient>(), _db.Repo<Conversation>(), _db.Repo<UserRole>());
        _delivery = new WebPushDelivery(
            _db.Repo<User>(), _db.Repo<PushSubscription>(), _db.Repo<TeacherOS.Domain.Tenancy.Tenant>(), badges, _db.UnitOfWork, _sender,
            NullLogger<WebPushDelivery>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private async Task<Guid> AddUserAsync(bool isActive = true, params string[] deviceEndpoints)
    {
        var user = new User
        {
            FirstName = "Test", LastName = "User", Email = $"{Guid.NewGuid():N}@teacheros.local",
            PasswordHash = "x", IsActive = isActive
        };
        _db.Context.Users.Add(user);
        foreach (var endpoint in deviceEndpoints)
            _db.Context.PushSubscriptions.Add(new PushSubscription
            {
                UserId = user.Id, Endpoint = endpoint,
                EndpointHash = PushSubscriptionService.HashEndpoint(endpoint),
                P256dh = PushTestData.Keys.P256dh, Auth = PushTestData.Keys.Auth
            });
        await _db.Context.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Deliver_SendsToEveryDeviceOfEachRecipient_AndNobodyElse()
    {
        var parent = await AddUserAsync(true, "https://fcm.googleapis.com/fcm/send/phone", "https://web.push.apple.com/ipad");
        await AddUserAsync(true, "https://fcm.googleapis.com/fcm/send/bystander");
        var noDevices = await AddUserAsync();

        await _delivery.DeliverAsync(_push, [parent, noDevices]);

        Assert.Equal(
            new[] { "https://fcm.googleapis.com/fcm/send/phone", "https://web.push.apple.com/ipad" },
            _sender.Sent.Select(s => s.Endpoint).Order());
        Assert.All(_sender.Sent, s => Assert.Equal(PushTestData.Keys.P256dh, s.P256dh));
    }

    [Fact]
    public async Task Deliver_SkipsDeactivatedAccounts()
    {
        var deactivated = await AddUserAsync(false, "https://fcm.googleapis.com/fcm/send/old-phone");

        await _delivery.DeliverAsync(_push, [deactivated]);

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Deliver_RemovesDevicesThePushServiceReportsGone_AndKeepsFailedOnes()
    {
        const string gone = "https://fcm.googleapis.com/fcm/send/uninstalled";
        const string flaky = "https://fcm.googleapis.com/fcm/send/service-hiccup";
        const string fine = "https://fcm.googleapis.com/fcm/send/fine";
        var user = await AddUserAsync(true, gone, flaky, fine);
        _sender.Results[gone] = WebPushSendResult.Gone;
        _sender.Results[flaky] = WebPushSendResult.Failed;

        await _delivery.DeliverAsync(_push, [user]);

        Assert.Equal(3, _sender.Sent.Count);
        var remaining = await _db.Context.PushSubscriptions.Select(s => s.Endpoint).ToListAsync();
        Assert.Equal(new[] { fine, flaky }, remaining.Order());
    }

    [Fact]
    public async Task Deliver_DoesNothingWhileWebPushIsNotConfigured()
    {
        var user = await AddUserAsync(true, PushTestData.ChromeEndpoint);
        _sender.IsConfigured = false;

        await _delivery.DeliverAsync(_push, [user]);

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Deliver_PutsEachRecipientsOwnUnreadTotalOnTheirAppIcon()
    {
        const string parentPhone = "https://fcm.googleapis.com/fcm/send/parent-phone";
        const string teacherPhone = "https://web.push.apple.com/teacher-phone";
        var parentUser = await AddUserAsync(true, parentPhone);
        var teacherUser = await AddUserAsync(true, teacherPhone);
        var teacherRole = new Role { Name = RoleNames.Teacher };
        _db.Context.UserRoles.Add(new UserRole { UserId = teacherUser, RoleId = teacherRole.Id, Role = teacherRole });

        // Notifications: two unread for the parent (plus one read), one for the teacher.
        AddNotification(parentUser, isRead: false);
        AddNotification(parentUser, isRead: false);
        AddNotification(parentUser, isRead: true);
        AddNotification(teacherUser, isRead: false);

        // The parent's thread: one staff reply they have not read, one they have; and one of
        // their own messages the (shared) staff inbox has not read.
        var readUpTo = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
        var parent = new Parent { TenantId = TenantId, UserId = parentUser, FirstName = "Hassan", LastName = "Ali" };
        var thread = new Conversation
        {
            TenantId = TenantId, ParticipantType = ConversationParticipantType.Parent,
            ParticipantUserId = parentUser, ParentId = parent.Id, LastMessageAtUtc = readUpTo,
            StaffLastReadAtUtc = readUpTo, ParticipantLastReadAtUtc = readUpTo
        };
        _db.Context.AddRange(parent, thread,
            Message(thread, sentByStaff: true, readUpTo.AddMinutes(-5)),
            Message(thread, sentByStaff: true, readUpTo.AddMinutes(5)),
            Message(thread, sentByStaff: false, readUpTo.AddMinutes(6)));

        // Another center's unread thread is none of this teacher's business.
        var elsewhere = new Conversation
        {
            TenantId = Guid.NewGuid(), ParticipantType = ConversationParticipantType.Parent,
            ParticipantUserId = Guid.NewGuid(), ParentId = parent.Id, LastMessageAtUtc = readUpTo
        };
        _db.Context.AddRange(elsewhere, Message(elsewhere, sentByStaff: false, readUpTo));
        await _db.Context.SaveChangesAsync();

        await _delivery.DeliverAsync(_push, [parentUser, teacherUser]);

        int BadgeOn(string endpoint)
        {
            using var json = JsonDocument.Parse(_sender.Sent.Single(s => s.Endpoint == endpoint).Payload);
            return json.RootElement.GetProperty("appBadge").GetInt32();
        }
        Assert.Equal(2 + 1, BadgeOn(parentPhone));
        Assert.Equal(1 + 1, BadgeOn(teacherPhone));
    }

    private void AddNotification(Guid userId, bool isRead)
    {
        var notification = new Notification
        {
            TenantId = TenantId, Type = NotificationType.Announcement, Title = "t", Message = "m"
        };
        _db.Context.Notifications.Add(notification);
        _db.Context.NotificationRecipients.Add(new NotificationRecipient
        {
            NotificationId = notification.Id, UserId = userId, IsRead = isRead
        });
    }

    private static ChatMessage Message(Conversation thread, bool sentByStaff, DateTime sentAtUtc) => new()
    {
        TenantId = thread.TenantId, ConversationId = thread.Id, SenderUserId = Guid.NewGuid(),
        SentByStaff = sentByStaff, Body = "…", SentAtUtc = sentAtUtc
    };

    [Fact]
    public void Payload_IsWhatAngularsServiceWorkerDisplays_AndOpensTheInboxOnTap()
    {
        var notification = new Notification
        {
            TenantId = TenantId, Type = NotificationType.AbsenceAlert,
            Title = "Absence alert", Message = "Omar was marked absent."
        };

        using var json = JsonDocument.Parse(WebPushDelivery.BuildPayload(WebPushMessage.For(notification), appBadge: 4));
        var shown = json.RootElement.GetProperty("notification");

        Assert.Equal("Absence alert", shown.GetProperty("title").GetString());
        Assert.Equal("Omar was marked absent.\n— Muthabr | مثابر", shown.GetProperty("body").GetString());
        Assert.Equal(notification.Id.ToString("N"), shown.GetProperty("tag").GetString());
        Assert.False(shown.GetProperty("renotify").GetBoolean());
        var click = shown.GetProperty("data").GetProperty("onActionClick").GetProperty("default");
        Assert.Equal("focusLastFocusedOrOpen", click.GetProperty("operation").GetString());
        Assert.Equal("/inbox", click.GetProperty("url").GetString());
        // Outside the notification object, where Angular's worker ignores it and the app's reads it.
        Assert.Equal(4, json.RootElement.GetProperty("appBadge").GetInt32());
    }

    [Fact]
    public void Payload_OfALiveLessonAlert_OpensThatLessonOnTap()
    {
        var lessonId = Guid.NewGuid();
        var live = new Notification
        {
            TenantId = TenantId, Type = NotificationType.LiveLesson, Title = "Live", Message = "Now",
            RelatedEntityType = "Lesson", RelatedEntityId = lessonId
        };

        using var json = JsonDocument.Parse(WebPushDelivery.BuildPayload(WebPushMessage.For(live), appBadge: 1));
        var click = json.RootElement.GetProperty("notification")
            .GetProperty("data").GetProperty("onActionClick").GetProperty("default");

        Assert.Equal($"/inbox?lesson={lessonId}", click.GetProperty("url").GetString());
        // Only a lesson's own alerts point anywhere but the inbox, whatever else a notification relates to.
        Assert.Equal("/inbox", WebPushMessage.ClickUrlFor(NotificationType.AbsenceAlert, lessonId));
    }

    [Fact]
    public void Payload_OfADiscussionAlert_OpensTheLessonsComments_AndReactionsShareOneQuietAlert()
    {
        var lessonId = Guid.NewGuid();
        Notification Alert(NotificationType type) => new()
        {
            TenantId = TenantId, Type = type, Title = "t", Message = "m",
            RelatedEntityType = "Lesson", RelatedEntityId = lessonId
        };

        var reply = WebPushMessage.For(Alert(NotificationType.LessonComment));
        var otherReply = WebPushMessage.For(Alert(NotificationType.LessonComment));
        var like = WebPushMessage.For(Alert(NotificationType.LessonCommentReaction));
        var love = WebPushMessage.For(Alert(NotificationType.LessonCommentReaction));

        Assert.Equal($"/inbox?comments={lessonId}", reply.ClickUrl);
        Assert.Equal($"/inbox?comments={lessonId}", like.ClickUrl);
        // Every reply is an alert of its own; reactions under one lesson replace each other silently.
        Assert.NotEqual(reply.Tag, otherReply.Tag);
        Assert.Equal(like.Tag, love.Tag);
        Assert.NotEqual(reply.Tag, like.Tag);
        Assert.False(love.Renotify);
    }

    [Fact]
    public void Payload_OfAChatMessage_IsTitledWithItsSender_KeepsOneAlertPerThread_AndOpensIt()
    {
        var conversationId = Guid.NewGuid();
        var message = new ChatMessageDto(
            Guid.NewGuid(), conversationId, Guid.NewGuid(), SentByStaff: false,
            "Ali Ahmed", SenderNameAr: "", "Is there class today?", DateTime.UtcNow);

        using var json = JsonDocument.Parse(WebPushDelivery.BuildPayload(WebPushMessage.ForChat(TenantId, message), appBadge: 2));
        var shown = json.RootElement.GetProperty("notification");

        Assert.Equal("Ali Ahmed", shown.GetProperty("title").GetString()); // no Arabic name: never blank
        Assert.Equal("Is there class today?\n— Muthabr | مثابر", shown.GetProperty("body").GetString());
        Assert.Equal($"chat-{conversationId:N}", shown.GetProperty("tag").GetString());
        Assert.True(shown.GetProperty("renotify").GetBoolean());
        Assert.Equal($"/inbox?chat={conversationId}", shown.GetProperty("data")
            .GetProperty("onActionClick").GetProperty("default").GetProperty("url").GetString());
    }

    [Fact]
    public void Payload_KeepsArabicCompact_AndCutsLongBodiesWithoutBreakingAnEmoji()
    {
        // 298 letters then an emoji straddling the cut: the cut must fall before it, not through it.
        var longArabic = new string('م', WebPushDelivery.MaxBodyLength - 2) + "🎉" + new string('م', 500);
        var payload = WebPushDelivery.BuildPayload(_push with { Title = "تنبيه غياب", Body = longArabic }, appBadge: 1);

        Assert.Contains("تنبيه غياب", payload);        // raw UTF-8, not \uXXXX escapes
        Assert.DoesNotContain("\\u", payload);
        Assert.True(Encoding.UTF8.GetByteCount(payload) < 2000, "must stay far below the 4 KB push limit");

        using var json = JsonDocument.Parse(payload);
        var shownBody = json.RootElement.GetProperty("notification").GetProperty("body").GetString()!;
        // The signature line comes after the cut, so a long message never pushes it off.
        Assert.EndsWith("\n— Muthabr | مثابر", shownBody);
        var body = shownBody[..shownBody.LastIndexOf('\n')];
        Assert.True(body.Length <= WebPushDelivery.MaxBodyLength);
        Assert.EndsWith("…", body);
        Assert.DoesNotContain('�', body);
        Assert.False(char.IsSurrogate(body[^2]));
    }
}

/// <summary>
/// Proves the sender speaks the real protocol, by playing the browser: the test owns a
/// device key pair, captures the request the sender would post to the push service,
/// verifies the VAPID signature (RFC 8292) and decrypts the body (RFC 8291) back to the
/// original payload. A library upgrade that breaks either fails here, not on a parent's phone.
/// </summary>
public class WebPushSenderTests
{
    private sealed class CapturingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public byte[]? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent("") };
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static byte[] UncompressedPoint(ECParameters key) => [4, .. key.Q.X!, .. key.Q.Y!];

    private static (WebPushSender Sender, CapturingHandler Handler, ECDsa VapidKey) Build(
        HttpStatusCode status = HttpStatusCode.Created, string subject = "mailto:push@muthabr.test")
    {
        var vapidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = vapidKey.ExportParameters(includePrivateParameters: true);
        var handler = new CapturingHandler(status);
        var sender = new WebPushSender(
            new StubFactory(handler),
            Options.Create(new WebPushOptions
            {
                PublicKey = Base64Url.EncodeToString(UncompressedPoint(parameters)),
                PrivateKey = Base64Url.EncodeToString(parameters.D!),
                Subject = subject
            }),
            Options.Create(new AppOptions { PublicWebUrl = "https://muthabr.test" }),
            NullLogger<WebPushSender>.Instance);
        return (sender, handler, vapidKey);
    }

    [Fact]
    public async Task Send_PostsAMessageTheBrowserCanDecrypt_SignedWithTheVapidKey()
    {
        var (sender, handler, vapidKey) = Build();
        using var device = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var devicePublic = UncompressedPoint(device.ExportParameters(false));
        var deviceAuth = RandomNumberGenerator.GetBytes(16);
        const string endpoint = "https://fcm.googleapis.com/fcm/send/device-one";
        const string payload = """{"notification":{"title":"تنبيه غياب","body":"Omar was marked absent."}}""";

        var result = await sender.SendAsync(
            endpoint, Base64Url.EncodeToString(devicePublic), Base64Url.EncodeToString(deviceAuth), payload);

        Assert.Equal(WebPushSendResult.Sent, result);
        var request = handler.Request!;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(endpoint, request.RequestUri!.ToString());
        Assert.Equal("aes128gcm", Assert.Single(request.Content!.Headers.ContentEncoding));
        Assert.Equal("259200", Assert.Single(request.Headers.GetValues("TTL")));     // 3 days
        Assert.Equal("high", Assert.Single(request.Headers.GetValues("Urgency")));

        // RFC 8292: Authorization: vapid t=<JWT signed by the server key>, k=<server public key>
        Assert.Equal("vapid", request.Headers.Authorization!.Scheme);
        var fields = VapidFields(request);
        Assert.Equal(sender.PublicKey, fields["k"]);
        var jwt = fields["t"].Split('.');
        Assert.Equal(3, jwt.Length);
        Assert.True(vapidKey.VerifyData(
            Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), Base64Url.DecodeFromChars(jwt[2]), HashAlgorithmName.SHA256),
            "the VAPID token must verify against the configured public key");
        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(jwt[1]));
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal("mailto:push@muthabr.test", claims.RootElement.GetProperty("sub").GetString());
        var expires = DateTimeOffset.FromUnixTimeSeconds(claims.RootElement.GetProperty("exp").GetInt64());
        Assert.InRange(expires, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(24)); // push services refuse longer

        Assert.Equal(payload, DecryptAsTheBrowserWould(handler.Body!, device, devicePublic, deviceAuth));
    }

    private static Dictionary<string, string> VapidFields(HttpRequestMessage request) =>
        request.Headers.Authorization!.Parameter!
            .Split(',', StringSplitOptions.TrimEntries)
            .ToDictionary(p => p[..p.IndexOf('=')], p => p[(p.IndexOf('=') + 1)..]);

    /// <summary>RFC 8291 §3.4 receiver side over an RFC 8188 "aes128gcm" single-record body.</summary>
    private static string DecryptAsTheBrowserWould(byte[] body, ECDiffieHellman device, byte[] devicePublic, byte[] deviceAuth)
    {
        var salt = body.AsSpan(0, 16);
        var recordSize = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16, 4));
        int keyIdLength = body[20];
        var senderPublic = body.AsSpan(21, keyIdLength).ToArray();
        var record = body.AsSpan(21 + keyIdLength);
        Assert.Equal(65, keyIdLength);
        Assert.True(record.Length <= recordSize);

        using var senderKey = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = senderPublic[1..33], Y = senderPublic[33..65] }
        });
        var sharedSecret = device.DeriveRawSecretAgreement(senderKey.PublicKey);

        byte[] keyInfo = [.. "WebPush: info\0"u8, .. devicePublic, .. senderPublic];
        var inputKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 32, deviceAuth, keyInfo);
        var contentKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, inputKey, 16, salt.ToArray(), "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, inputKey, 12, salt.ToArray(), "Content-Encoding: nonce\0"u8.ToArray());

        var plaintext = new byte[record.Length - 16];
        using var aes = new AesGcm(contentKey, tagSizeInBytes: 16);
        aes.Decrypt(nonce, record[..^16], record[^16..], plaintext);

        // Padding: data, then the 0x02 last-record delimiter, then optional zeros.
        var end = plaintext.AsSpan().TrimEnd((byte)0);
        Assert.Equal(2, end[^1]);
        return Encoding.UTF8.GetString(end[..^1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, WebPushSendResult.Gone)]             // unsubscribed
    [InlineData(HttpStatusCode.NotFound, WebPushSendResult.Gone)]         // expired registration
    [InlineData(HttpStatusCode.Forbidden, WebPushSendResult.Failed)]      // key mismatch: keep the row
    [InlineData(HttpStatusCode.TooManyRequests, WebPushSendResult.Failed)]
    [InlineData(HttpStatusCode.InternalServerError, WebPushSendResult.Failed)]
    public async Task Send_MapsThePushServicesAnswer(HttpStatusCode status, WebPushSendResult expected)
    {
        var (sender, _, _) = Build(status);

        var result = await sender.SendAsync(
            PushTestData.ChromeEndpoint, RealDeviceKey(), PushTestData.Keys.Auth, "{}");

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task Send_NeverThrows_WhenTheStoredSubscriptionIsUnusable()
    {
        var (sender, _, _) = Build();

        // A point that is not on the curve cannot be encrypted to.
        var result = await sender.SendAsync(PushTestData.ChromeEndpoint, PushTestData.Keys.P256dh, PushTestData.Keys.Auth, "{}");

        Assert.Equal(WebPushSendResult.Failed, result);
    }

    [Fact]
    public async Task WithoutKeys_TheChannelIsOff_AndSendsNothing()
    {
        var handler = new CapturingHandler(HttpStatusCode.Created);
        var sender = new WebPushSender(new StubFactory(handler), Options.Create(new WebPushOptions()),
            Options.Create(new AppOptions()), NullLogger<WebPushSender>.Instance);

        Assert.False(sender.IsConfigured);
        Assert.Null(sender.PublicKey);
        Assert.Equal(WebPushSendResult.Failed,
            await sender.SendAsync(PushTestData.ChromeEndpoint, RealDeviceKey(), PushTestData.Keys.Auth, "{}"));
        Assert.Null(handler.Request);
    }

    [Fact]
    public void MistypedKeys_TurnTheChannelOff_InsteadOfBreakingStartup()
    {
        var sender = new WebPushSender(
            new StubFactory(new CapturingHandler(HttpStatusCode.Created)),
            Options.Create(new WebPushOptions { PublicKey = "not-a-key", PrivateKey = "also-not-a-key" }),
            Options.Create(new AppOptions()), NullLogger<WebPushSender>.Instance);

        Assert.False(sender.IsConfigured);
        Assert.Null(sender.PublicKey);
    }

    [Fact]
    public async Task EmptySubject_FallsBackToThePublicSiteUrl()
    {
        var (sender, handler, _) = Build(subject: "");

        await sender.SendAsync(PushTestData.ChromeEndpoint, RealDeviceKey(), PushTestData.Keys.Auth, "{}");

        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(VapidFields(handler.Request!)["t"].Split('.')[1]));
        Assert.Equal("https://muthabr.test", claims.RootElement.GetProperty("sub").GetString());
    }

    private static string RealDeviceKey()
    {
        using var device = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Base64Url.EncodeToString(UncompressedPoint(device.ExportParameters(false)));
    }
}
