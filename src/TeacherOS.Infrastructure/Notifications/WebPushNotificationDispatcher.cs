using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// Web Push leg of notification dispatch: every device a recipient enabled notifications
/// on gets it as a system notification, app open or not. Best-effort — in-app rows are
/// already saved. Delivery is detached from the request for the same reason as WhatsApp:
/// an announcement to a whole center is hundreds of HTTP calls, and marking a class
/// absent must not wait on any of them.
/// </summary>
public sealed class WebPushNotificationDispatcher(
    IWebPushSender sender,
    IServiceScopeFactory scopeFactory,
    ILogger<WebPushNotificationDispatcher> logger) : INotificationDispatcher
{
    public Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (!sender.IsConfigured || userIds.Count == 0) return Task.CompletedTask;

        // Only captured data crosses the boundary; the work gets its own scope because the
        // request's DbContext is disposed (and not thread-safe) by the time this runs.
        var push = new WebPushMessage(
            notification.Id, notification.Type, notification.Title, notification.Message, notification.RelatedEntityId);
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
                    await scope.ServiceProvider.GetRequiredService<WebPushDelivery>()
                        .DeliverAsync(push, recipients, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Web push delivery failed for notification {NotificationId}; in-app delivery is unaffected",
                        push.NotificationId);
                }
            }, CancellationToken.None);
        }

        return Task.CompletedTask;
    }
}

/// <summary>The parts of a notification a push carries, detached from the entity.</summary>
public sealed record WebPushMessage(
    Guid NotificationId, NotificationType Type, string Title, string Message, Guid? RelatedEntityId = null);

/// <summary>
/// Sends one notification to every device of its recipients and drops the devices the
/// push services report as gone, so dead registrations never accumulate.
/// </summary>
public sealed class WebPushDelivery(
    IRepository<User> users,
    IRepository<PushSubscription> subscriptions,
    IUnitOfWork unitOfWork,
    IWebPushSender sender,
    ILogger<WebPushDelivery> logger)
{
    /// <summary>Concurrent sends per notification: quick for a whole center, polite to the push services.</summary>
    private const int MaxParallelSends = 8;

    /// <summary>A push payload is capped at 4 KB encrypted and Arabic is two bytes a letter,
    /// so long announcements are cut here; the inbox the tap opens has the full text.</summary>
    public const int MaxBodyLength = 300;

    /// <summary>Where a tap lands. The SPA forwards it to the recipient's own inbox, since
    /// the server cannot know which of the three shells that account uses.</summary>
    public const string ClickUrl = "/inbox";

    /// <summary>
    /// Where a tap on this push lands. A live-lesson alert names its lesson, and the SPA takes
    /// a student straight into it: a push is the one alert that opens the installed app on
    /// every phone (a link tapped in a chat opens wherever the phone decides), so it must not
    /// leave them one screen short of the class.
    /// </summary>
    public static string ClickUrlFor(WebPushMessage push) =>
        push is { Type: NotificationType.LiveLesson, RelatedEntityId: { } lessonId }
            ? $"{ClickUrl}?lesson={lessonId}"
            : ClickUrl;

    public async Task DeliverAsync(WebPushMessage push, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (!sender.IsConfigured || userIds.Count == 0) return;

        var activeUserIds = users.Query().Where(u => userIds.Contains(u.Id) && u.IsActive).Select(u => u.Id);
        var devices = await subscriptions.Query()
            .Where(s => activeUserIds.Contains(s.UserId))
            .ToListAsync(ct);
        if (devices.Count == 0) return;

        var payload = BuildPayload(push);
        var gone = new List<PushSubscription>();
        var sent = 0;
        await Parallel.ForEachAsync(devices,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelSends, CancellationToken = ct },
            async (device, token) =>
            {
                var result = await sender.SendAsync(device.Endpoint, device.P256dh, device.Auth, payload, token);
                if (result == WebPushSendResult.Sent) Interlocked.Increment(ref sent);
                else if (result == WebPushSendResult.Gone) lock (gone) gone.Add(device);
            });

        if (gone.Count > 0)
        {
            foreach (var device in gone) subscriptions.Remove(device);
            await unitOfWork.SaveChangesAsync(ct);
        }

        logger.LogInformation(
            "Web push notification {Type} delivered to {Sent}/{Total} device(s); {Gone} expired registration(s) removed",
            push.Type, sent, devices.Count, gone.Count);
    }

    /// <summary>
    /// The JSON shape Angular's service worker displays by itself: a top-level
    /// <c>notification</c> object is shown as-is, and <c>data.onActionClick</c> tells it what
    /// a tap does — focus the app if it is already open (the page then routes itself to the
    /// same address), otherwise open it at <see cref="ClickUrlFor"/>.
    /// </summary>
    public static string BuildPayload(WebPushMessage push)
    {
        var body = push.Message;
        if (body.Length > MaxBodyLength)
        {
            // Never cut between the two halves of an emoji.
            var cut = char.IsHighSurrogate(body[MaxBodyLength - 2]) ? MaxBodyLength - 2 : MaxBodyLength - 1;
            body = body[..cut].TrimEnd() + "…";
        }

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
                // One system notification per in-app one: a redelivery replaces, never stacks.
                tag = push.NotificationId.ToString("N"),
                data = new
                {
                    onActionClick = new Dictionary<string, object>
                    {
                        ["default"] = new { operation = "focusLastFocusedOrOpen", url = ClickUrlFor(push) }
                    }
                }
            }
        }, PayloadJson);
    }

    /// <summary>Arabic as UTF-8 rather than \uXXXX escapes, which would triple its size
    /// against the payload cap. Safe: the JSON is never embedded in markup.</summary>
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
