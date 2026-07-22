using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Lessons;

/// <summary>
/// A discussion comment under a lesson, written by an enrolled student or by staff.
/// One level of threading: a reply points at a top-level comment via ParentCommentId.
/// </summary>
public class LessonComment : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    public Guid AuthorUserId { get; set; }
    /// <summary>Denormalized so the thread can badge teacher replies without a role lookup.</summary>
    public bool AuthorIsStaff { get; set; }
    public Guid? ParentCommentId { get; set; }
    public required string Body { get; set; }
    public bool IsDeleted { get; set; }

    public Lesson? Lesson { get; set; }
    public LessonComment? ParentComment { get; set; }
    public ICollection<LessonCommentReaction> Reactions { get; set; } = new List<LessonCommentReaction>();
}

/// <summary>One reaction per user per comment; changing the emoji replaces the previous one.</summary>
public class LessonCommentReaction : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonCommentId { get; set; }
    public Guid UserId { get; set; }
    public required string Emoji { get; set; }

    public LessonComment? Comment { get; set; }
}
