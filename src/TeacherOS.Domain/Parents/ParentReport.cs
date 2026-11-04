using TeacherOS.Domain.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Parents;

public enum ParentReportTrigger
{
    /// <summary>A teacher sent it from the group's mastery map.</summary>
    Manual = 1,
    /// <summary>The Friday job sent it.</summary>
    Scheduled = 2
}

/// <summary>
/// One weekly progress report sent to a student's parents. Kept so a student's parents hear
/// at most one report a week however it was sent, and so staff can see when and what.
/// </summary>
public class ParentReport : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime SentAtUtc { get; set; }
    public ParentReportTrigger Trigger { get; set; }
    /// <summary>"ar" or "en".</summary>
    public required string Language { get; set; }
    public required string Message { get; set; }
    /// <summary>Parents reached: portal accounts notified plus phone-only parents messaged.</summary>
    public int RecipientCount { get; set; }
    public Guid? SentByUserId { get; set; }

    public Student? Student { get; set; }
}
