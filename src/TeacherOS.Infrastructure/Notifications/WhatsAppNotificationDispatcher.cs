using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>
/// WhatsApp leg of notification dispatch. Recipient phone numbers come from the
/// student/parent profiles linked to the recipient accounts (that's where centers
/// actually keep them), falling back to the account's own number. Sends run in the
/// background with jittered delays — WhatsApp bans numbers that machine-gun
/// identical bursts, so pacing is deliberate, not an optimization.
/// </summary>
public sealed class WhatsAppNotificationDispatcher(
    IRepository<User> users,
    IRepository<Student> students,
    IRepository<Parent> parents,
    IRepository<TeacherOS.Domain.Tenancy.Tenant> tenants,
    IWhatsAppSenderResolver whatsAppResolver,
    IOptions<AppOptions> appOptions,
    ILogger<WhatsAppNotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return;

        // The center's own linked number wins; the server-level instance is a fallback.
        // The resolver picks the center's gateway (WaPilot unless the NexusWa pilot flag
        // is set) along with the matching credentials.
        var tenantCreds = await tenants.Query()
            .Where(t => t.Id == notification.TenantId)
            .Select(t => new
            {
                t.Name, t.NameAr, t.WhatsAppGateway, t.WhatsAppIdInstance, t.WhatsAppApiToken, t.NexusWaInstanceId
            })
            .FirstOrDefaultAsync(ct);
        var route = whatsAppResolver.Resolve(tenantCreds?.WhatsAppGateway,
            tenantCreds?.WhatsAppIdInstance, tenantCreds?.WhatsAppApiToken, tenantCreds?.NexusWaInstanceId);
        if (!route.CanSend) return;

        var accountPhones = await users.Query()
            .Where(u => userIds.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.PhoneNumber })
            .ToListAsync(ct);
        var studentPhones = await students.Query()
            .Where(s => s.UserId != null && userIds.Contains(s.UserId.Value))
            .Select(s => new { UserId = s.UserId!.Value, s.PhoneNumber })
            .ToListAsync(ct);
        var parentPhones = await parents.Query()
            .Where(p => p.UserId != null && userIds.Contains(p.UserId.Value))
            .Select(p => new { UserId = p.UserId!.Value, p.PhoneNumber })
            .ToListAsync(ct);

        var countryCode = appOptions.Value.DefaultPhoneCountryCode;
        var numbers = accountPhones
            .Select(a =>
                studentPhones.FirstOrDefault(s => s.UserId == a.Id)?.PhoneNumber
                ?? parentPhones.FirstOrDefault(p => p.UserId == a.Id)?.PhoneNumber
                ?? a.PhoneNumber)
            .Select(phone => WhatsAppLink.TryNormalize(phone, countryCode))
            .Where(digits => digits is not null)
            .Select(digits => digits!)
            .Distinct()
            .ToList();
        if (numbers.Count == 0) return;

        var text = NotificationChatText.Compose(notification, appOptions.Value.PublicWebUrl,
            MessageBranding.CenterName(tenantCreds?.Name, tenantCreds?.NameAr));
        var type = notification.Type;

        // Detached from the request: pacing 30 parents would otherwise hold the
        // teacher's HTTP call for a minute+. Only captured data crosses the boundary
        // (the route holds strings and singleton senders, nothing scoped).
        _ = Task.Run(async () =>
        {
            var sent = 0;
            foreach (var number in numbers)
            {
                var ok = await route.SendAsync(number, text, CancellationToken.None);
                if (ok) sent++;
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(2500, 4500)));
            }
            logger.LogInformation("WhatsApp notification {Type} delivered to {Sent}/{Total} number(s)",
                type, sent, numbers.Count);
        }, CancellationToken.None);
    }
}
