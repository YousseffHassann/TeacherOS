using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Picks the WhatsApp sender for one center. Callers pass the center's stored gateway
/// choice and credentials (they already load these alongside every send) and get back a
/// self-contained route; the gateway branch lives here and nowhere else. With the flag
/// unset or WaPilot the route is exactly today's path: the server-default sender with the
/// center's WaPilot credentials.
/// </summary>
public interface IWhatsAppSenderResolver
{
    TenantWhatsAppRoute Resolve(
        TenantWhatsAppGateway? gateway,
        string? waPilotIdInstance,
        string? waPilotApiToken,
        string? nexusWaInstanceId);
}

/// <summary>
/// A resolved sender plus the center's credentials for it. Holds only strings and
/// singleton senders, so it is safe to capture into the detached <c>Task.Run</c> bodies
/// the dispatchers use for paced sends.
/// </summary>
public sealed record TenantWhatsAppRoute(
    IWhatsAppSender Sender, string? IdInstance, string? ApiToken, bool HasTenantInstance)
{
    /// <summary>Mirrors the dispatchers' historical pre-check: a center-linked instance,
    /// or the server-level fallback instance.</summary>
    public bool CanSend => HasTenantInstance || Sender.IsConfigured;

    /// <summary>The historical send branch, centralized: center instance first, server
    /// fallback second, quiet false when neither exists.</summary>
    public Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default) =>
        HasTenantInstance
            ? Sender.SendAsync(IdInstance!, ApiToken ?? "", phoneDigits, text, ct)
            : Sender.IsConfigured
                ? Sender.SendAsync(phoneDigits, text, ct)
                : Task.FromResult(false);
}

/// <summary>
/// NexusWa instance lifecycle, for Account settings. Unlike WaPilot — where the center
/// pastes credentials created in an external dashboard — NexusWa instances are created by
/// TeacherOS itself against the platform's tenant API key, so linking is: create once,
/// start, poll <see cref="IWhatsAppSender.GetInstanceStateAsync"/> for the rotating QR.
/// </summary>
public interface INexusWaGateway
{
    /// <summary>True when the server has a NexusWa base URL and API key configured.</summary>
    bool IsConfigured { get; }

    /// <summary>Creates an instance and returns its id, or null on failure (logged).</summary>
    Task<string?> CreateInstanceAsync(string name, CancellationToken ct = default);

    /// <summary>Starts (or restarts) an instance so it can produce a pairing QR.</summary>
    Task<bool> StartInstanceAsync(string instanceId, CancellationToken ct = default);

    /// <summary>State mapped onto the Account-settings vocabulary, with the pairing QR
    /// (bare base64, data-URI prefix stripped) while unlinked.</summary>
    Task<WhatsAppInstanceState> GetInstanceStateAsync(string instanceId, CancellationToken ct = default);

    /// <summary>Unlinks the number (WhatsApp → Linked devices side is dropped).</summary>
    Task<bool> LogoutInstanceAsync(string instanceId, CancellationToken ct = default);

    /// <summary>Deletes the instance on the platform (removes its session and history).</summary>
    Task<bool> DeleteInstanceAsync(string instanceId, CancellationToken ct = default);
}

/// <summary>
/// TeacherOS's record of NexusWa opt-outs, keyed by the NexusWa instance id (what the
/// send path knows about a center). NexusWa is authoritative for opt-out state; this store
/// only mirrors its signals so the pilot path stops targeting a number instead of
/// collecting 403s. Implementations resolve the owning center from the instance id and
/// must never throw into a send path.
/// </summary>
public interface IWhatsAppOptOutStore
{
    Task<bool> IsOptedOutAsync(string nexusWaInstanceId, string phoneDigits, CancellationToken ct = default);

    /// <summary>Records an opt-out signal. Idempotent; unknown instance ids are ignored.</summary>
    Task RecordAsync(string nexusWaInstanceId, string phoneDigits, string source, CancellationToken ct = default);
}
