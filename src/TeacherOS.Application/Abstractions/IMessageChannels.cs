namespace TeacherOS.Application.Abstractions;

/// <summary>Transactional email (password resets etc.), distinct from the bulk
/// notification dispatcher. Implementations must be best-effort-safe to call
/// when unconfigured (<see cref="IsConfigured"/> false → no-op).</summary>
public interface IEmailSender
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>Live state of a linked-number instance, plus the pairing QR while unlinked.</summary>
public sealed record WhatsAppInstanceState(string State, string? QrBase64, string? Phone);

/// <summary>Direct WhatsApp messages through a linked-number gateway (WaPilot, or the
/// NexusWa pilot). Credentials are per-center (the teacher links their own number); the
/// parameterless overload uses the server-level fallback instance, if any.</summary>
public interface IWhatsAppSender
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default);
    Task<bool> SendAsync(string idInstance, string apiToken, string phoneDigits, string text, CancellationToken ct = default);
    /// <summary>State ("authorized", "notAuthorized", …) with the pairing QR when unlinked.</summary>
    Task<WhatsAppInstanceState> GetInstanceStateAsync(string idInstance, string apiToken, CancellationToken ct = default);
}

/// <summary>Direct messages through the tenant's Telegram bot.</summary>
public interface ITelegramSender
{
    bool IsConfigured { get; }
    /// <summary>Bot username (without @) once resolved; null when unconfigured.</summary>
    Task<string?> GetBotUsernameAsync(CancellationToken ct = default);
    Task<bool> SendAsync(long chatId, string text, CancellationToken ct = default);
}

/// <summary>What a push service answered for one device.</summary>
public enum WebPushSendResult
{
    Sent,
    /// <summary>The device unsubscribed or the registration expired — never retry, drop the row.</summary>
    Gone,
    /// <summary>Anything else (push service down, rejected keys): keep the row, try next time.</summary>
    Failed
}

/// <summary>Web Push (the browser/installed-app notification channel). Off until the
/// server has a VAPID key pair; <see cref="PublicKey"/> is the half browsers subscribe with.</summary>
public interface IWebPushSender
{
    bool IsConfigured { get; }
    /// <summary>VAPID public key (base64url); null when unconfigured.</summary>
    string? PublicKey { get; }
    Task<WebPushSendResult> SendAsync(string endpoint, string p256dh, string auth, string payload, CancellationToken ct = default);
}
