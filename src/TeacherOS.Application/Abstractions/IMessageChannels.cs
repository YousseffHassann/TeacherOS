namespace TeacherOS.Application.Abstractions;

/// <summary>Transactional email (password resets etc.), distinct from the bulk
/// notification dispatcher. Implementations must be best-effort-safe to call
/// when unconfigured (<see cref="IsConfigured"/> false → no-op).</summary>
public interface IEmailSender
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>Direct WhatsApp messages through a linked-number gateway (Green-API).</summary>
public interface IWhatsAppSender
{
    bool IsConfigured { get; }
    /// <summary>Sends to an international number (digits only, e.g. 2010…). Best-effort.</summary>
    Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default);
}

/// <summary>Direct messages through the tenant's Telegram bot.</summary>
public interface ITelegramSender
{
    bool IsConfigured { get; }
    /// <summary>Bot username (without @) once resolved; null when unconfigured.</summary>
    Task<string?> GetBotUsernameAsync(CancellationToken ct = default);
    Task<bool> SendAsync(long chatId, string text, CancellationToken ct = default);
}
