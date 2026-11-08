using TeacherOS.Application.Common;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// A notification as the text of a chat message (Telegram, WhatsApp). A chat is read outside
/// the app, so it opens with the center's name and the Muthabr mark, and a notification about
/// something to open carries its link there; the inbox and the push alert already land inside
/// the app and keep the text alone.
/// </summary>
public static class NotificationChatText
{
    public static string Compose(Notification notification, string publicWebUrl, string? centerName)
    {
        var text = $"📢 {notification.Title}\n\n{notification.Message}";
        if (LinkFor(notification, publicWebUrl) is { } link) text = $"{text}\n\n{link}";
        return MessageBranding.WithHeader(text, centerName);
    }

    /// <summary>Where the notification points in the SPA; null when it points nowhere.</summary>
    public static string? LinkFor(Notification notification, string publicWebUrl) =>
        notification is { Type: NotificationType.LiveLesson, RelatedEntityId: { } lessonId }
            // The student's lesson page, never the stream itself: joining there applies the
            // lesson's access and fee rules and counts attendance, which a bare stream link
            // would walk around.
            ? $"{publicWebUrl.TrimEnd('/')}/portal/lessons/{lessonId}"
            : null;
}
