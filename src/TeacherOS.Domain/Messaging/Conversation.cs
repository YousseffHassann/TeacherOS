using TeacherOS.Domain.Common;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Messaging;

public enum ConversationParticipantType
{
    Student = 1,
    Parent = 2
}

/// <summary>
/// A direct-message thread between the center's staff and one portal user (a student or a
/// parent). The staff side is shared: every Teacher/CenterAdmin of the tenant sees the same
/// inbox, so read state is tracked per side rather than per user.
/// </summary>
public class Conversation : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public ConversationParticipantType ParticipantType { get; set; }
    /// <summary>The portal account on the other side of the thread (a student's or parent's User).</summary>
    public Guid ParticipantUserId { get; set; }
    /// <summary>Set when <see cref="ParticipantType"/> is Student.</summary>
    public Guid? StudentId { get; set; }
    /// <summary>Set when <see cref="ParticipantType"/> is Parent.</summary>
    public Guid? ParentId { get; set; }

    /// <summary>Denormalized from the latest message so the inbox sorts without joining.</summary>
    public DateTime LastMessageAtUtc { get; set; }
    public string? LastMessagePreview { get; set; }
    public DateTime? StaffLastReadAtUtc { get; set; }
    public DateTime? ParticipantLastReadAtUtc { get; set; }

    public Student? Student { get; set; }
    public Parent? Parent { get; set; }
    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}

public class ChatMessage : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid SenderUserId { get; set; }
    /// <summary>Denormalized side flag — unread counts split on it without resolving roles.</summary>
    public bool SentByStaff { get; set; }
    public required string Body { get; set; }
    public DateTime SentAtUtc { get; set; }

    public Conversation? Conversation { get; set; }
}
