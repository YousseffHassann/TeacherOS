using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Infrastructure.Notifications;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    /// <summary>Off by default — in-app notifications always work; email is additive.</summary>
    public bool Enabled { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@teacheros.local";
    public string FromName { get; set; } = "Muthabr | مثابر";
}

/// <summary>
/// Email channel behind <see cref="INotificationDispatcher"/>. In-app rows are already
/// persisted by the notification service before dispatch, so email is best-effort:
/// failures are logged, never propagated — a dead SMTP server must not break
/// attendance marking or payment reminders.
/// </summary>
public sealed class SmtpNotificationDispatcher(
    IRepository<User> users,
    IOptions<SmtpOptions> options,
    ILogger<SmtpNotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task DispatchAsync(
        Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        var smtp = options.Value;
        if (!smtp.Enabled || string.IsNullOrWhiteSpace(smtp.Host) || userIds.Count == 0)
            return; // in-app only

        var addresses = await users.Query()
            .Where(u => userIds.Contains(u.Id) && u.IsActive)
            .Select(u => u.Email)
            .ToListAsync(ct);
        if (addresses.Count == 0) return;

        try
        {
            using var client = new SmtpClient(smtp.Host, smtp.Port)
            {
                EnableSsl = smtp.UseSsl,
                Credentials = string.IsNullOrWhiteSpace(smtp.UserName)
                    ? null
                    : new NetworkCredential(smtp.UserName, smtp.Password)
            };
            using var message = new MailMessage
            {
                From = new MailAddress(smtp.FromAddress, smtp.FromName),
                Subject = notification.Title,
                Body = notification.Message
            };
            foreach (var address in addresses)
                message.Bcc.Add(address); // BCC: recipients never see each other

            await client.SendMailAsync(message, ct);
            logger.LogInformation("Emailed notification {Type} to {Count} recipient(s)",
                notification.Type, addresses.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Email dispatch failed for notification {NotificationId}; in-app delivery is unaffected",
                notification.Id);
        }
    }
}
