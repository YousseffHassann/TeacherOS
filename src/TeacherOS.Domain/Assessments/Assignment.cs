using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Assessments;

public enum AssessmentStatus
{
    Draft = 1,
    Published = 2,
    Closed = 3
}

public class Assignment : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Null means the assignment targets every group of the course.</summary>
    public Guid? GroupId { get; set; }
    public Guid? LessonId { get; set; }
    public required string Title { get; set; }
    public string? Instructions { get; set; }
    public DateTime? DueDateUtc { get; set; }
    public decimal MaxScore { get; set; } = 10;
    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
    /// <summary>The curriculum topic the assignment practises. It has no per-question
    /// breakdown, so the whole score counts toward this one topic on the mastery map.</summary>
    public Guid? TopicId { get; set; }
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public Group? Group { get; set; }
    public Topic? Topic { get; set; }
    public ICollection<AssignmentSubmission> Submissions { get; set; } = new List<AssignmentSubmission>();
}

public enum SubmissionStatus
{
    Submitted = 1,
    Late = 2
}

public class AssignmentSubmission : BaseEntity
{
    public Guid AssignmentId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public SubmissionStatus Status { get; set; } = SubmissionStatus.Submitted;
    public string? TextAnswer { get; set; }
    public decimal? Score { get; set; }
    public string? Feedback { get; set; }
    public DateTime? GradedAtUtc { get; set; }
    public Guid? GradedByUserId { get; set; }

    public Assignment? Assignment { get; set; }
    public Student? Student { get; set; }
}
