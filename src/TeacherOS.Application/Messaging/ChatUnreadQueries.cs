using TeacherOS.Domain.Messaging;

namespace TeacherOS.Application.Messaging;

/// <summary>
/// What counts as unread on each side of a thread. Shared by the nav badge and the number on
/// the installed app's icon, so the two can never disagree.
/// </summary>
public static class ChatUnreadQueries
{
    /// <summary>Portal messages the staff side has not read yet, across the shared inbox.</summary>
    public static IQueryable<ChatMessage> UnreadByStaff(this IQueryable<Conversation> conversations) =>
        conversations
            .Where(c => c.Student != null || c.Parent != null) // hidden threads must not count
            .SelectMany(c => c.Messages.Where(m => !m.SentByStaff &&
                (c.StaffLastReadAtUtc == null || m.SentAtUtc > c.StaffLastReadAtUtc)));

    /// <summary>Staff messages the participant has not read yet in these threads.</summary>
    public static IQueryable<ChatMessage> UnreadByParticipant(this IQueryable<Conversation> conversations) =>
        conversations
            .SelectMany(c => c.Messages.Where(m => m.SentByStaff &&
                (c.ParticipantLastReadAtUtc == null || m.SentAtUtc > c.ParticipantLastReadAtUtc)));
}
