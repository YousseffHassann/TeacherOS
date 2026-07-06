using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Identity;

/// <summary>
/// Refresh tokens are stored as SHA-256 hashes; the raw value is only ever returned
/// to the client once. Tokens are rotated on every refresh.
/// </summary>
public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAtUtc is null && DateTime.UtcNow < ExpiresAtUtc;
}
