using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Students;

/// <summary>
/// A per-student identification QR code, valid for a single calendar month.
/// A fresh token is issued automatically when a new month begins (lazy rotation),
/// so codes "renew" monthly without a scheduled job. The QR image encodes only the
/// opaque <see cref="Token"/>; scanning it resolves the student server-side.
/// </summary>
public class StudentQrCode : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    /// <summary>Cryptographically random, URL-safe token embedded in the QR image.</summary>
    public required string Token { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public DateTime ValidFromUtc { get; set; }
    public DateTime ValidToUtc { get; set; }
    public bool IsRevoked { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Student? Student { get; set; }

    public bool IsValidAt(DateTime utcNow) =>
        !IsRevoked && utcNow >= ValidFromUtc && utcNow < ValidToUtc;
}
