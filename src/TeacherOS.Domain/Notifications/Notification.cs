using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Notifications;

public enum NotificationType
{
    Announcement = 1,
    PaymentReminder = 2,
    HomeworkReminder = 3,
    AbsenceAlert = 4,
    GradePosted = 5,
    System = 6,
    PaymentReceipt = 7,
    /// <summary>A student signed up through a registration link; sent to the center's staff.</summary>
    StudentSignup = 8,
    /// <summary>How a student placed in a live Arena game; sent to the parents.</summary>
    ArenaResult = 9,
    /// <summary>A lesson went live; sent to the lesson's students and their parents.</summary>
    LiveLesson = 10,
    /// <summary>A new comment or reply in a lesson's discussion; sent to the replied-to author
    /// and, when a student posted, to the center's staff.</summary>
    LessonComment = 11,
    /// <summary>Someone reacted to a comment in a lesson's discussion; sent to its author.</summary>
    LessonCommentReaction = 12,
    /// <summary>The weekly progress report from the mastery map; sent to the parents.</summary>
    ProgressReport = 13
}

public static class NotificationTypes
{
    /// <summary>
    /// A lesson discussion is conversation, not news: the inbox and the device alert carry it,
    /// and a WhatsApp, Telegram or email message per comment or reaction would be noise (and
    /// WhatsApp volume puts the center's number at risk).
    /// </summary>
    public static bool IsInAppOnly(this NotificationType type) =>
        type is NotificationType.LessonComment or NotificationType.LessonCommentReaction;
}

public class Notification : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public NotificationType Type { get; set; }
    public required string Title { get; set; }
    public required string Message { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? RelatedEntityType { get; set; }
    public Guid? RelatedEntityId { get; set; }

    public ICollection<NotificationRecipient> Recipients { get; set; } = new List<NotificationRecipient>();
}

public class NotificationRecipient : BaseEntity
{
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }

    public Notification? Notification { get; set; }
}
