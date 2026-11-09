using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Lessons;

/// <summary>How students get into a lesson.</summary>
public enum LessonAccessMode
{
    /// <summary>Delivered to its groups only — how every lesson worked before lessons were sold.</summary>
    Groups = 0,
    /// <summary>Its groups get it as part of their course; anyone else in the center can buy it.</summary>
    GroupsOrPurchase = 1,
    /// <summary>A course of its own: everyone, group members included, enrolls by paying.</summary>
    PurchaseOnly = 2
}

/// <summary>How a student came to own a lesson.</summary>
public enum LessonEnrollmentSource
{
    /// <summary>Paid online through the center's payment gateway.</summary>
    Online = 1,
    /// <summary>Redeemed a single-use unlock code the center sold or handed out.</summary>
    Code = 2,
    /// <summary>Enrolled by staff (cash at the desk, a scholarship, a make-up).</summary>
    Staff = 3
}

/// <summary>
/// A student's own enrollment in one lesson, independent of their groups: the lesson is treated
/// as a course of its own. One row per student and lesson — a renewal extends the same row, so
/// the history of how they paid lives on the payments, not in duplicate enrollments.
/// </summary>
public class LessonEnrollment : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    public Guid StudentId { get; set; }
    public LessonEnrollmentSource Source { get; set; }
    /// <summary>What was paid for the latest enrollment; null for a code or a free grant.</summary>
    public decimal? AmountPaid { get; set; }
    /// <summary>The payment that bought it (online or recorded at the desk). Excluded from
    /// tuition balances, which only settle subscriptions.</summary>
    public Guid? PaymentTransactionId { get; set; }
    /// <summary>The unlock code that was redeemed for it.</summary>
    public Guid? LessonCodeId { get; set; }
    public DateTime EnrolledAtUtc { get; set; }
    /// <summary>End of the access window; null means the lesson is theirs for good.</summary>
    public DateTime? ExpiresAtUtc { get; set; }
    /// <summary>Set when staff withdrew access or the payment was refunded.</summary>
    public DateTime? RevokedAtUtc { get; set; }

    public Lesson? Lesson { get; set; }
    public Student? Student { get; set; }

    public bool IsActiveAt(DateTime nowUtc) =>
        RevokedAtUtc is null && (ExpiresAtUtc is null || ExpiresAtUtc > nowUtc);

    /// <summary>
    /// Starts or renews the enrollment. A window still running is extended from its current end,
    /// so buying again early never loses paid days; otherwise the window starts now.
    /// </summary>
    public void Grant(LessonEnrollmentSource source, int? accessDays, DateTime nowUtc)
    {
        var stillOpen = IsActiveAt(nowUtc) && EnrolledAtUtc != default;
        var from = stillOpen && ExpiresAtUtc is { } end ? end : nowUtc;
        if (!stillOpen) EnrolledAtUtc = nowUtc;
        Source = source;
        RevokedAtUtc = null;
        ExpiresAtUtc = accessDays is { } days
            ? (stillOpen && ExpiresAtUtc is null ? null : from.AddDays(days))
            : null;
        AmountPaid = null;
        PaymentTransactionId = null;
        LessonCodeId = null;
    }
}

/// <summary>
/// A single-use unlock code for one lesson — the printed card a center sells at the desk or
/// through a bookshop, the way Egyptian students already buy access to a lesson. Redeeming it
/// in the portal enrolls the student.
/// </summary>
public class LessonCode : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    /// <summary>The code as printed, from an alphabet without look-alike characters.</summary>
    public required string Code { get; set; }
    /// <summary>Optional batch note ("Bookshop — March").</summary>
    public string? Label { get; set; }
    /// <summary>A concurrency token: two students redeeming the same card at once cannot both win.</summary>
    public DateTime? RedeemedAtUtc { get; set; }
    public Guid? RedeemedByStudentId { get; set; }

    public Lesson? Lesson { get; set; }
    public Student? RedeemedBy { get; set; }
}
