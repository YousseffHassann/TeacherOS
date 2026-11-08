using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// Telegram leg of notification dispatch: recipients who linked a chat get the
/// notification as a bot message. Best-effort — in-app rows are already saved.
/// </summary>
public sealed class TelegramNotificationDispatcher(
    IRepository<User> users,
    IRepository<TeacherOS.Domain.Tenancy.Tenant> tenants,
    ITelegramSender telegram,
    IOptions<AppOptions> appOptions,
    ILogger<TelegramNotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (!telegram.IsConfigured || userIds.Count == 0) return;

        var chatIds = await users.Query()
            .Where(u => userIds.Contains(u.Id) && u.IsActive && u.TelegramChatId != null)
            .Select(u => u.TelegramChatId!.Value)
            .ToListAsync(ct);
        if (chatIds.Count == 0) return;

        var centerName = await MessageBranding.CenterNameAsync(tenants, notification.TenantId, ct);
        var text = NotificationChatText.Compose(notification, appOptions.Value.PublicWebUrl, centerName);
        var sent = 0;
        foreach (var chatId in chatIds)
            if (await telegram.SendAsync(chatId, text, ct))
                sent++;

        logger.LogInformation("Telegram notification {Type} delivered to {Sent}/{Total} linked chat(s)",
            notification.Type, sent, chatIds.Count);
    }
}

/// <summary>Fans dispatch out to every configured channel; each leg is independent. In-app-only
/// types (<see cref="NotificationTypes.IsInAppOnly"/>) stop after the device alert.</summary>
public sealed class CompositeNotificationDispatcher(
    SmtpNotificationDispatcher smtp,
    TelegramNotificationDispatcher telegram,
    WhatsAppNotificationDispatcher whatsApp,
    WebPushNotificationDispatcher webPush) : INotificationDispatcher
{
    public async Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        // Push first: it only hands off to a background task, so the device alert is not
        // queued behind an SMTP round-trip and a Telegram message per recipient.
        await webPush.DispatchAsync(notification, userIds, ct);
        if (notification.Type.IsInAppOnly()) return;
        await smtp.DispatchAsync(notification, userIds, ct);
        await telegram.DispatchAsync(notification, userIds, ct);
        await whatsApp.DispatchAsync(notification, userIds, ct);
    }
}
