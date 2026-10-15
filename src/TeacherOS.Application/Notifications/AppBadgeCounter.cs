using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Messaging;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Application.Notifications;

/// <summary>
/// The number an installed app shows on its icon, per person: everything still waiting for
/// them — unread notifications plus unread chat messages, the same two badges their shell
/// shows. Every push carries it, so the icon is right while the app is closed. Chat threads
/// are per center: call this inside the recipients' tenant scope.
/// </summary>
public sealed class AppBadgeCounter(
    IRepository<NotificationRecipient> notificationRecipients,
    IRepository<Conversation> conversations,
    IRepository<UserRole> userRoles)
{
    public async Task<IReadOnlyDictionary<Guid, int>> CountAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        var counts = await notificationRecipients.Query()
            .Where(r => userIds.Contains(r.UserId) && !r.IsRead)
            .GroupBy(r => r.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

        // Students and parents: their own thread.
        var participantUnread = await conversations.Query()
            .Where(c => userIds.Contains(c.ParticipantUserId))
            .UnreadByParticipant()
            .GroupBy(m => m.Conversation!.ParticipantUserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        foreach (var row in participantUnread)
            counts[row.UserId] = counts.GetValueOrDefault(row.UserId) + row.Count;

        // Staff share one inbox, so they share its unread count.
        var staffUserIds = await userRoles.Query()
            .Where(ur => userIds.Contains(ur.UserId) &&
                (ur.Role!.Name == RoleNames.Teacher || ur.Role.Name == RoleNames.CenterAdmin))
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(ct);
        if (staffUserIds.Count > 0)
        {
            var staffUnread = await conversations.Query().UnreadByStaff().CountAsync(ct);
            foreach (var userId in staffUserIds)
                counts[userId] = counts.GetValueOrDefault(userId) + staffUnread;
        }

        return counts;
    }
}
