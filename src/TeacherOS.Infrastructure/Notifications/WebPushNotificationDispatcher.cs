using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Messaging;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// Web Push leg of notification dispatch: every device a recipient enabled notifications
/// on gets it as a system notification, app open or not. Best-effort — in-app rows are
/// already saved.
/// </summary>
public sealed class WebPushNotificationDispatcher(BackgroundWebPush background) : INotificationDispatcher
{
    public Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        background.Send(WebPushMessage.For(notification), userIds);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Web Push leg of a chat message: it lands on the other side's phone like any messenger's,
/// app open or not. Best-effort — the message is saved and open apps already got it live.
/// </summary>
public sealed class WebPushChatNotifier(BackgroundWebPush background) : IChatPushNotifier
{
    public Task MessageSentAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientUserIds, ChatMessageDto message, CancellationToken ct = default)
    {
        background.Send(WebPushMessage.ForChat(tenantId, message), recipientUserIds);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Runs a delivery detached from the request, for the same reason as WhatsApp: an
/// announcement to a whole center is hundreds of HTTP calls, and marking a class absent or
/// sending a chat message must not wait on any of them.
/// </summary>
public sealed class BackgroundWebPush(
    IWebPushSender sender,
    IServiceScopeFactory scopeFactory,
    ILogger<BackgroundWebPush> logger)
{
    public void Send(WebPushMessage push, IReadOnlyCollection<Guid> userIds)
    {
        if (!sender.IsConfigured || userIds.Count == 0) return;

        // Only captured data crosses the boundary; the work gets its own scope because the
        // request's DbContext is disposed (and not thread-safe) by the time this runs.
        var recipients = userIds.ToArray();
        // SuppressFlow: the request's HttpContext is an AsyncLocal and would otherwise ride
        // into the task, where the new scope's ICurrentUser would read a context that is
        // ending or already recycled. The delivery runs as nobody, like a hosted service.
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    // ...inside the recipients' center, whose chat threads their badge counts read.
                    scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>()
                        .Set(push.TenantId, userId: null, roles: []);
                    await scope.ServiceProvider.GetRequiredService<WebPushDelivery>()
                        .DeliverAsync(push, recipients, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Web push delivery failed for {Kind} {Tag}; in-app delivery is unaffected",
                        push.Kind, push.Tag);
                }
            }, CancellationToken.None);
        }
    }
}

/// <summary>The parts of a push, detached from whatever raised it.</summary>
/// <param name="TenantId">The recipients' center.</param>
/// <param name="Kind">What raised it, for the delivery log.</param>
/// <param name="Tag">A device keeps one alert per tag: a later push with the same tag replaces
/// the earlier one instead of stacking another.</param>
/// <param name="ClickUrl">Where a tap lands.</param>
/// <param name="Renotify">Sound and vibrate again when replacing an alert with the same tag.</param>
public sealed record WebPushMessage(
    Guid TenantId, string Kind, string Tag, string Title, string Body, string ClickUrl, bool Renotify = false)
{
    /// <summary>Where a tap lands. The SPA forwards it to the recipient's own inbox, since
    /// the server cannot know which of the three shells that account uses.</summary>
    public const string InboxUrl = "/inbox";

    /// <summary>One system notification per in-app one: a redelivery replaces, never stacks.
    /// Reactions are the exception — a well-liked comment would otherwise buzz its author once
    /// per like, so the reactions under one lesson share an alert that updates silently.</summary>
    public static WebPushMessage For(Notification notification) => new(
        notification.TenantId, notification.Type.ToString(),
        notification is { Type: NotificationType.LessonCommentReaction, RelatedEntityId: { } lessonId }
            ? $"reactions-{lessonId:N}"
            : notification.Id.ToString("N"),
        notification.Title, notification.Message,
        ClickUrlFor(notification.Type, notification.RelatedEntityId));

    /// <summary>
    /// A chat message, titled with its sender like any messenger's. One alert per thread: the
    /// next message replaces it (and buzzes again) rather than piling up, and a tap opens that
    /// thread — the SPA's inbox route forwards <c>?chat=</c> to the account's own chat page.
    /// </summary>
    public static WebPushMessage ForChat(Guid tenantId, ChatMessageDto message) => new(
        tenantId, "ChatMessage", $"chat-{message.ConversationId:N}",
        string.IsNullOrWhiteSpace(message.SenderNameAr)
            ? message.SenderName
            : ValidationMessages.L(message.SenderName, message.SenderNameAr),
        message.Body, $"{InboxUrl}?chat={message.ConversationId}", Renotify: true);

    /// <summary>
    /// Where a tap on a notification's push lands. A live-lesson alert names its lesson, and the
    /// SPA takes a student straight into it: a push is the one alert that opens the installed app
    /// on every phone (a link tapped in a chat opens wherever the phone decides), so it must not
    /// leave them one screen short of the class. A comment or reaction opens that lesson's
    /// discussion (<c>?comments=</c>), on the staff lesson page or the student's.
    /// </summary>
    public static string ClickUrlFor(NotificationType type, Guid? relatedEntityId) =>
        (type, relatedEntityId) switch
        {
            (NotificationType.LiveLesson, { } lessonId) => $"{InboxUrl}?lesson={lessonId}",
            (NotificationType.LessonComment or NotificationType.LessonCommentReaction, { } lessonId)
                => $"{InboxUrl}?comments={lessonId}",
            _ => InboxUrl
        };
}

/// <summary>
/// Sends one push to every device of its recipients and drops the devices the push services
/// report as gone, so dead registrations never accumulate.
/// </summary>
public sealed class WebPushDelivery(
    IRepository<User> users,
    IRepository<PushSubscription> subscriptions,
    IRepository<TeacherOS.Domain.Tenancy.Tenant> tenants,
    AppBadgeCounter badges,
    IUnitOfWork unitOfWork,
    IWebPushSender sender,
    ILogger<WebPushDelivery> logger)
{
    /// <summary>Concurrent sends per push: quick for a whole center, polite to the push services.</summary>
    private const int MaxParallelSends = 8;

    /// <summary>A push payload is capped at 4 KB encrypted and Arabic is two bytes a letter,
    /// so long texts are cut here; the screen the tap opens has the full text.</summary>
    public const int MaxBodyLength = 300;

    public async Task DeliverAsync(WebPushMessage push, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (!sender.IsConfigured || userIds.Count == 0) return;

        var activeUserIds = users.Query().Where(u => userIds.Contains(u.Id) && u.IsActive).Select(u => u.Id);
        var devices = await subscriptions.Query()
            .Where(s => activeUserIds.Contains(s.UserId))
            .ToListAsync(ct);
        if (devices.Count == 0) return;

        // Each person's own count rides along for their app icon, so payloads are per person.
        var owners = devices.Select(d => d.UserId).Distinct().ToList();
        var counts = await badges.CountAsync(owners, ct);
        var centerName = await MessageBranding.CenterNameAsync(tenants, push.TenantId, ct);
        var payloads = owners.ToDictionary(id => id,
            id => BuildPayload(push, counts.GetValueOrDefault(id), centerName));

        var gone = new List<PushSubscription>();
        var sent = 0;
        await Parallel.ForEachAsync(devices,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelSends, CancellationToken = ct },
            async (device, token) =>
            {
                var result = await sender.SendAsync(device.Endpoint, device.P256dh, device.Auth, payloads[device.UserId], token);
                if (result == WebPushSendResult.Sent) Interlocked.Increment(ref sent);
                else if (result == WebPushSendResult.Gone) lock (gone) gone.Add(device);
            });

        if (gone.Count > 0)
        {
            foreach (var device in gone) subscriptions.Remove(device);
            await unitOfWork.SaveChangesAsync(ct);
        }

        logger.LogInformation(
            "Web push {Kind} delivered to {Sent}/{Total} device(s); {Gone} expired registration(s) removed",
            push.Kind, sent, devices.Count, gone.Count);
    }

    /// <summary>
    /// The JSON shape Angular's service worker displays by itself: a top-level
    /// <c>notification</c> object is shown as-is, and <c>data.onActionClick</c> tells it what
    /// a tap does — focus the app if it is already open (the page then routes itself to the
    /// same address), otherwise open it at <see cref="WebPushMessage.ClickUrl"/>.
    /// <c>appBadge</c> is the app's own addition, read by its worker (web/public/sw.js): the
    /// recipient's unread total, shown on the installed app's icon.
    /// The body ends with the center's name and the Muthabr mark, added after the cut so a
    /// long message never pushes it off.
    /// </summary>
    public static string BuildPayload(WebPushMessage push, int appBadge, string? centerName = null)
    {
        var body = push.Body;
        if (body.Length > MaxBodyLength)
        {
            // Never cut between the two halves of an emoji.
            var cut = char.IsHighSurrogate(body[MaxBodyLength - 2]) ? MaxBodyLength - 2 : MaxBodyLength - 1;
            body = body[..cut].TrimEnd() + "…";
        }
        body = $"{body}\n— {MessageBranding.Signature(centerName)}";

        return JsonSerializer.Serialize(new
        {
            notification = new
            {
                title = push.Title,
                body,
                icon = "/icons/icon-192.png",
                badge = "/icons/badge-96.png",
                // Titles and bodies are Arabic or English depending on who triggered them.
                dir = "auto",
                tag = push.Tag,
                renotify = push.Renotify,
                data = new
                {
                    onActionClick = new Dictionary<string, object>
                    {
                        ["default"] = new { operation = "focusLastFocusedOrOpen", url = push.ClickUrl }
                    }
                }
            },
            appBadge
        }, PayloadJson);
    }

    /// <summary>Arabic as UTF-8 rather than \uXXXX escapes, which would triple its size
    /// against the payload cap. Safe: the JSON is never embedded in markup.</summary>
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
