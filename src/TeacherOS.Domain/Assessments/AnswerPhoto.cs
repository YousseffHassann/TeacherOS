using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Assessments;

/// <summary>
/// A photo a student attached to an answer: a page of handwritten working, a diagram drawn on
/// paper, a figure sketched in the drawing pad. It belongs either to one question of an exam
/// attempt (<see cref="ExamAttemptId"/> + <see cref="ExamQuestionId"/>) or to the student's
/// homework for an assignment (<see cref="AssignmentId"/>) — never both. It hangs off the
/// attempt / assignment rather than the answer row because photos are uploaded while the
/// student is still working, before any answer has been submitted.
/// </summary>
public class AnswerPhoto : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? ExamAttemptId { get; set; }
    public Guid? ExamQuestionId { get; set; }
    public Guid? AssignmentId { get; set; }

    /// <summary>Storage-relative path returned by <c>IFileStorage.SaveAsync</c> — never a public URL.</summary>
    public required string StoragePath { get; set; }
    public int SortOrder { get; set; }
}
