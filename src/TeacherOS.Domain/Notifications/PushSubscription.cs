using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Notifications;

/// <summary>
/// One browser (or installed home-screen app) that agreed to receive Web Push for a user.
/// A user has one row per device; a device belongs to whoever signed in on it last, so the
/// row is re-pointed at login and removed at logout. Not tenant-owned, like
/// <see cref="Identity.RefreshToken"/>: it hangs off the account, and delivery runs in a
/// background scope that has no tenant context.
/// </summary>
public class PushSubscription : BaseEntity
{
    public Guid UserId { get; set; }

    /// <summary>The push service URL the browser handed out. Unguessable, and possession of
    /// it is what authorizes removing the row (the same capability model as a refresh token).</summary>
    public required string Endpoint { get; set; }

    /// <summary>SHA-256 hex of <see cref="Endpoint"/> — the unique lookup key, because the
    /// endpoint itself is too long for a SQL Server index.</summary>
    public required string EndpointHash { get; set; }

    /// <summary>The browser's P-256 public key (base64url) the payload is encrypted to.</summary>
    public required string P256dh { get; set; }

    /// <summary>The browser's authentication secret (base64url).</summary>
    public required string Auth { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
