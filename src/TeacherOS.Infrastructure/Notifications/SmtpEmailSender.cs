using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Notifications;

/// <summary>Transactional mail (password resets etc.) over the same Smtp settings
/// the notification dispatcher uses. Best-effort: failures log and return false.</summary>
public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public bool IsConfigured =>
        options.Value.Enabled && !string.IsNullOrWhiteSpace(options.Value.Host);

    public async Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!IsConfigured) return false;

        var smtp = options.Value;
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
                Subject = subject,
                Body = body
            };
            message.To.Add(to);
            await client.SendMailAsync(message, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Transactional email to {To} failed", to);
            return false;
        }
    }
}
