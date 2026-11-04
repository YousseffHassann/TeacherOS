using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Practice;

public enum RematchStatus
{
    /// <summary>Questions still unanswered; the student can come back to it.</summary>
    Open = 1,
    /// <summary>Every question answered; the score and XP are final.</summary>
    Completed = 2
}

/// <summary>Only formats the server can grade on the spot, so feedback is instant.</summary>
public enum RematchQuestionType
{
    Mcq = 1,
    TrueFalse = 2,
    /// <summary>A typed answer, matched leniently against the bank's expected answer.</summary>
    ShortAnswer = 3
}

/// <summary>
/// A short personal practice round: approved bank questions on the topics the student is
/// weakest in (per the mastery map), answered one at a time with instant feedback. Its
/// answers count back toward the mastery map, and finishing earns Arena XP.
/// </summary>
public class RematchSet : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid CourseId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public RematchStatus Status { get; set; } = RematchStatus.Open;
    public int QuestionCount { get; set; }
    /// <summary>Bumped by every answer; also the concurrency token, so a double tap cannot
    /// answer the same question twice or award the XP twice.</summary>
    public int AnsweredCount { get; set; }
    public int CorrectCount { get; set; }
    public int XpAwarded { get; set; }

    public Student? Student { get; set; }
    public Course? Course { get; set; }
    public ICollection<RematchQuestion> Questions { get; set; } = new List<RematchQuestion>();
}

/// <summary>A frozen copy of a bank question, like an exam question: later bank edits never
/// change what the student answered.</summary>
public class RematchQuestion : BaseEntity
{
    public Guid RematchSetId { get; set; }
    /// <summary>The bank question this was copied from (provenance only, no constraint), used
    /// to avoid serving a question the student recently got right.</summary>
    public Guid? BankQuestionId { get; set; }
    public Guid TopicId { get; set; }
    public int SortOrder { get; set; }
    public RematchQuestionType QuestionType { get; set; }
    public required string QuestionText { get; set; }
    /// <summary>TrueFalse: "true"/"false". ShortAnswer: the accepted answer. Null for MCQ.</summary>
    public string? CorrectAnswer { get; set; }
    public string? Explanation { get; set; }

    public DateTime? AnsweredAtUtc { get; set; }
    public Guid? SelectedOptionId { get; set; }
    /// <summary>TrueFalse: "true"/"false"; ShortAnswer: what the student typed.</summary>
    public string? AnswerText { get; set; }
    public bool? IsCorrect { get; set; }

    public RematchSet? Set { get; set; }
    public Topic? Topic { get; set; }
    public ICollection<RematchOption> Options { get; set; } = new List<RematchOption>();
}

public class RematchOption : BaseEntity
{
    public Guid RematchQuestionId { get; set; }
    public required string OptionText { get; set; }
    public bool IsCorrect { get; set; }
    public int SortOrder { get; set; }
}
