using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Identity;

/// <summary>
/// One password-reset request. Carries two secrets, both stored hashed:
/// a long URL-safe token (email link) and a short numeric code (Telegram).
/// A request is single-use, short-lived, and locks after too many wrong codes.
/// </summary>
public class PasswordResetToken : BaseEntity
{
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public required string CodeHash { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
    public int FailedCodeAttempts { get; set; }
}
