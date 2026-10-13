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
    LiveLesson = 10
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
