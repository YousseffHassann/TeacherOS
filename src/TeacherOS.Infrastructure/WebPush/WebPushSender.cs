using System.Net;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.WebPush;

public sealed class WebPushOptions
{
    public const string SectionName = "WebPush";

    /// <summary>VAPID key pair (base64url, as printed by the generator in docs/deployment.md).
    /// Both empty = the channel is off. The pair is the server's identity towards the push
    /// services: every device subscribes against <see cref="PublicKey"/>, so replacing the
    /// pair silently orphans every existing subscription until that device re-subscribes.</summary>
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";

    /// <summary>Contact the push services may use about this sender — a <c>mailto:</c> or
    /// <c>https:</c> URL. Empty = the site's public URL (App:PublicWebUrl).</summary>
    public string Subject { get; set; } = "";
}

/// <summary>
/// Web Push (RFC 8030) sender: encrypts the payload to the device's keys (RFC 8291) and
/// signs the request with the server's VAPID key (RFC 8292). One endpoint per device, hosted
/// by the browser vendor (Google, Apple, Mozilla, Microsoft) — there is no account to create
/// and nothing to pay, only the key pair.
///
/// Best-effort like every other channel: failures are logged and reported, never thrown.
/// </summary>
public sealed class WebPushSender : IWebPushSender, IDisposable
{
    /// <summary>How long a push service keeps a message for a device that is offline. Long
    /// enough to survive a phone that was off overnight; anything older is stale next to the
    /// in-app inbox, which keeps every notification regardless.</summary>
    private static readonly TimeSpan TimeToLive = TimeSpan.FromDays(3);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WebPushSender> _logger;
    private readonly VapidAuthentication? _vapid;

    public WebPushSender(
        IHttpClientFactory httpClientFactory,
        IOptions<WebPushOptions> options,
        IOptions<AppOptions> appOptions,
        ILogger<WebPushSender> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        var push = options.Value;
        if (string.IsNullOrWhiteSpace(push.PublicKey) || string.IsNullOrWhiteSpace(push.PrivateKey))
            return;

        try
        {
            _vapid = new VapidAuthentication(push.PublicKey.Trim(), push.PrivateKey.Trim())
            {
                Subject = string.IsNullOrWhiteSpace(push.Subject) ? appOptions.Value.PublicWebUrl : push.Subject.Trim()
            };
            PublicKey = push.PublicKey.Trim();
        }
        catch (Exception ex)
        {
            // A mistyped key must not take down the flows that notify (attendance, grading):
            // the channel stays off, exactly as if it were unconfigured.
            logger.LogError(ex, "WebPush keys are not a valid VAPID pair — web push is disabled");
        }
    }

    public bool IsConfigured => _vapid is not null;

    public string? PublicKey { get; }

    public async Task<WebPushSendResult> SendAsync(
        string endpoint, string p256dh, string auth, string payload, CancellationToken ct = default)
    {
        if (_vapid is null) return WebPushSendResult.Failed;

        try
        {
            var http = _httpClientFactory.CreateClient(nameof(WebPushSender));
            http.Timeout = TimeSpan.FromSeconds(15);
            var client = new PushServiceClient(http)
            {
                DefaultAuthentication = _vapid,
                // The RFC 8292 header. The library's older "WebPush" scheme is refused by Apple.
                DefaultAuthenticationScheme = VapidAuthenticationScheme.Vapid,
                // A throttled push service must not park a delivery batch: report and move on.
                AutoRetryAfter = false
            };

            var subscription = new PushSubscription { Endpoint = endpoint };
            subscription.SetKey(PushEncryptionKeyName.P256DH, p256dh);
            subscription.SetKey(PushEncryptionKeyName.Auth, auth);

            var message = new PushMessage(payload)
            {
                TimeToLive = (int)TimeToLive.TotalSeconds,
                // High, or Android holds the message until the phone next wakes from Doze.
                Urgency = PushMessageUrgency.High
            };

            await client.RequestPushMessageDeliveryAsync(subscription, message, ct);
            return WebPushSendResult.Sent;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return WebPushSendResult.Gone;
        }
        catch (PushServiceClientException ex)
        {
            // 401/403 here almost always means the VAPID pair changed since the device subscribed.
            _logger.LogWarning("Web push rejected by {Host} with {Status}: {Body}",
                HostOf(endpoint), (int)ex.StatusCode, ex.Body);
            return WebPushSendResult.Failed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Web push to {Host} failed", HostOf(endpoint));
            return WebPushSendResult.Failed;
        }
    }

    public void Dispose() => _vapid?.Dispose();

    /// <summary>Only the host is ever logged: the full endpoint is a capability URL.</summary>
    private static string HostOf(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ? uri.Host : "(invalid endpoint)";
}
