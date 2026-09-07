using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Lessons;

public sealed record LessonCommentReactionSummaryDto(string Emoji, int Count, bool ReactedByMe);

public sealed record LessonCommentDto(
    Guid Id,
    Guid LessonId,
    Guid? ParentCommentId,
    Guid AuthorUserId,
    string AuthorName,
    string? AuthorNameAr,
    bool AuthorIsStaff,
    string Body,
    DateTime CreatedAtUtc,
    IReadOnlyList<LessonCommentReactionSummaryDto> Reactions,
    bool CanDelete);

/// <summary>
/// The whole discussion under a lesson plus its lock state. <see cref="IsClosed"/> tells
/// the client to hide the composer for students; <see cref="CanClose"/> is true for staff,
/// who see the close/reopen control and can still post while the thread is closed.
/// </summary>
public sealed record LessonCommentThreadDto(
    bool IsClosed,
    bool CanClose,
    IReadOnlyList<LessonCommentDto> Comments);

public sealed record AddLessonCommentRequest(string Body, Guid? ParentCommentId);

public sealed record SetReactionRequest(string Emoji);

public sealed record SetCommentsClosedRequest(bool Closed);

public interface ILessonCommentService
{
    /// <summary>Whole thread for a lesson, oldest first; replies carry ParentCommentId.</summary>
    Task<LessonCommentThreadDto> GetForLessonAsync(Guid lessonId, CancellationToken ct = default);
    /// <summary>Students are refused while the thread is closed; staff can always post.</summary>
    Task<LessonCommentDto> AddAsync(Guid lessonId, AddLessonCommentRequest request, CancellationToken ct = default);
    /// <summary>Staff only: locks or reopens the discussion. Idempotent.</summary>
    Task<LessonCommentThreadDto> SetClosedAsync(Guid lessonId, SetCommentsClosedRequest request, CancellationToken ct = default);
    /// <summary>Authors delete their own comments; staff can moderate any. Replies go with the parent.</summary>
    Task DeleteAsync(Guid lessonId, Guid commentId, CancellationToken ct = default);
    /// <summary>Adds or replaces the caller's single reaction on a comment.</summary>
    Task<LessonCommentDto> SetReactionAsync(Guid lessonId, Guid commentId, SetReactionRequest request, CancellationToken ct = default);
    Task<LessonCommentDto> RemoveReactionAsync(Guid lessonId, Guid commentId, CancellationToken ct = default);
}

public sealed class LessonCommentService(
    IRepository<Lesson> lessons,
    IRepository<LessonComment> comments,
    IRepository<LessonCommentReaction> reactions,
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    IRepository<User> users,
    IPaymentService payments,
    ILessonGateService lessonGates,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<AddLessonCommentRequest> addValidator,
    IValidator<SetReactionRequest> reactionValidator) : ILessonCommentService
{
    /// <summary>The reaction palette; SetReaction rejects anything else.</summary>
    public static readonly IReadOnlyList<string> AllowedEmojis = ["👍", "❤️", "😂", "😮", "😢", "🎉"];

    private bool IsStaff =>
        currentUser.IsInRole(RoleNames.Teacher) ||
        currentUser.IsInRole(RoleNames.CenterAdmin) ||
        currentUser.IsInRole(RoleNames.PlatformAdmin);

    public async Task<LessonCommentThreadDto> GetForLessonAsync(Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await RequireLessonAccessAsync(lessonId, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();

        // Correlated lookup instead of an inner join: a comment must not vanish from the
        // thread when its author's User row is soft-deleted.
        var rows = await comments.Query()
            .Where(c => c.LessonId == lessonId)
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Select(c => new
            {
                c.Id, c.LessonId, c.ParentCommentId, c.AuthorUserId, c.AuthorIsStaff, c.Body, c.CreatedAtUtc,
                Author = users.Query().Where(u => u.Id == c.AuthorUserId)
                    .Select(u => new { Name = u.FirstName + " " + u.LastName, NameAr = (u.FirstNameAr + " " + u.LastNameAr).Trim() })
                    .FirstOrDefault(),
                Reactions = c.Reactions.Select(r => new { r.Emoji, r.UserId }).ToList(),
            })
            .ToListAsync(ct);

        var thread = rows.Select(r => new LessonCommentDto(
            r.Id, r.LessonId, r.ParentCommentId, r.AuthorUserId,
            r.Author?.Name ?? "", string.IsNullOrWhiteSpace(r.Author?.NameAr) ? null : r.Author.NameAr, r.AuthorIsStaff,
            r.Body, r.CreatedAtUtc,
            Summarize(r.Reactions.Select(x => (x.Emoji, x.UserId)), userId),
            r.AuthorUserId == userId || IsStaff)).ToList();

        return new LessonCommentThreadDto(lesson.CommentsClosed, IsStaff, thread);
    }

    public async Task<LessonCommentDto> AddAsync(Guid lessonId, AddLessonCommentRequest request, CancellationToken ct = default)
    {
        await addValidator.ValidateAndThrowAsync(request, ct);
        var lesson = await RequireLessonAccessAsync(lessonId, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();

        // Staff bypass the lock so the teacher can answer open questions or leave a
        // closing note; students are refused for top-level comments and replies alike.
        if (lesson.CommentsClosed && !IsStaff)
            throw new ConflictException(ValidationMessages.L(
                "Comments are closed on this lesson.",
                "التعليقات مغلقة على هذا الدرس."));

        if (request.ParentCommentId is { } parentId)
        {
            var parent = await comments.Query()
                .FirstOrDefaultAsync(c => c.Id == parentId && c.LessonId == lessonId, ct)
                ?? throw new NotFoundException(nameof(LessonComment), parentId);
            if (parent.ParentCommentId is not null)
                throw new ConflictException(ValidationMessages.L(
                    "Replies can only be added to top-level comments.",
                    "يمكن الرد على التعليقات الرئيسية فقط."));
        }

        var comment = new LessonComment
        {
            TenantId = lesson.TenantId,
            LessonId = lessonId,
            AuthorUserId = userId,
            AuthorIsStaff = IsStaff,
            ParentCommentId = request.ParentCommentId,
            Body = request.Body.Trim(),
        };
        await comments.AddAsync(comment, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return await BuildDtoAsync(lessonId, comment.Id, ct);
    }

    public async Task<LessonCommentThreadDto> SetClosedAsync(Guid lessonId, SetCommentsClosedRequest request, CancellationToken ct = default)
    {
        if (!IsStaff) throw new ForbiddenAccessException();
        var lesson = await RequireLessonAccessAsync(lessonId, ct);

        if (lesson.CommentsClosed != request.Closed)
        {
            lesson.CommentsClosed = request.Closed;
            await unitOfWork.SaveChangesAsync(ct);
        }

        return await GetForLessonAsync(lessonId, ct);
    }

    public async Task DeleteAsync(Guid lessonId, Guid commentId, CancellationToken ct = default)
    {
        await RequireLessonAccessAsync(lessonId, ct);
        var comment = await comments.Query()
            .FirstOrDefaultAsync(c => c.Id == commentId && c.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonComment), commentId);
        if (!IsStaff && comment.AuthorUserId != currentUser.UserId)
            throw new ForbiddenAccessException();

        var replies = await comments.Query()
            .Where(c => c.ParentCommentId == commentId)
            .ToListAsync(ct);
        foreach (var reply in replies) comments.Remove(reply);
        comments.Remove(comment);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<LessonCommentDto> SetReactionAsync(Guid lessonId, Guid commentId, SetReactionRequest request, CancellationToken ct = default)
    {
        await reactionValidator.ValidateAndThrowAsync(request, ct);
        await RequireLessonAccessAsync(lessonId, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var comment = await comments.Query()
            .FirstOrDefaultAsync(c => c.Id == commentId && c.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonComment), commentId);

        var existing = await reactions.Query()
            .FirstOrDefaultAsync(r => r.LessonCommentId == commentId && r.UserId == userId, ct);
        if (existing is null)
        {
            await reactions.AddAsync(new LessonCommentReaction
            {
                TenantId = comment.TenantId,
                LessonCommentId = commentId,
                UserId = userId,
                Emoji = request.Emoji,
            }, ct);
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Concurrent double-tap raced the unique (comment, user) index — the other
                // request won the insert; retry as an update of that row.
                unitOfWork.DiscardChanges();
                var winner = await reactions.Query()
                    .FirstAsync(r => r.LessonCommentId == commentId && r.UserId == userId, ct);
                winner.Emoji = request.Emoji;
                await unitOfWork.SaveChangesAsync(ct);
            }
        }
        else
        {
            existing.Emoji = request.Emoji;
            await unitOfWork.SaveChangesAsync(ct);
        }

        return await BuildDtoAsync(lessonId, commentId, ct);
    }

    public async Task<LessonCommentDto> RemoveReactionAsync(Guid lessonId, Guid commentId, CancellationToken ct = default)
    {
        await RequireLessonAccessAsync(lessonId, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        // Bind the comment to the requested lesson BEFORE touching anything, so the
        // access check above cannot be sidestepped with a foreign comment id.
        _ = await comments.Query()
            .FirstOrDefaultAsync(c => c.Id == commentId && c.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonComment), commentId);
        var existing = await reactions.Query()
            .FirstOrDefaultAsync(r => r.LessonCommentId == commentId && r.UserId == userId, ct);
        if (existing is not null)
        {
            reactions.Remove(existing);
            await unitOfWork.SaveChangesAsync(ct);
        }
        return await BuildDtoAsync(lessonId, commentId, ct);
    }

    /// <summary>Staff pass on tenant scope; students must be actively enrolled in the published
    /// lesson's group (or course when group-less) — the same rules the resource grants enforce.</summary>
    private async Task<Lesson> RequireLessonAccessAsync(Guid lessonId, CancellationToken ct)
    {
        var lesson = await lessons.Query().Include(l => l.Sessions).FirstOrDefaultAsync(l => l.Id == lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        if (IsStaff) return lesson;

        if (!lesson.IsPublished)
            throw new NotFoundException(nameof(Lesson), lessonId);

        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "No student profile is linked to this account.",
                "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.",
                "حسابك غير نشط — تواصل مع السنتر."));

        // Payment lapse locks materials newer than the paid period.
        var paidThrough = await payments.GetPaidThroughUtcAsync(student.Id, ct);
        if (paidThrough is { } limit && clock.UtcNow > limit
            && (lesson.LessonDateUtc ?? lesson.CreatedAtUtc) > limit)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This lesson is locked until the fees are settled.",
                "هذا الدرس مقفول حتى سداد المصاريف."));

        // Same progression gate the lesson page and resource grants enforce.
        await lessonGates.EnsureNotLockedAsync(student.Id, lesson.Id, ct);

        var enrolled = await enrollments.Query().AnyAsync(LessonAudience.EnrolledIn(lesson, student.Id), ct);
        if (!enrolled)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "You are not enrolled in this lesson's group.",
                "أنت غير مسجّل في مجموعة هذا الدرس."));

        return lesson;
    }

    /// <summary>Scoped by lesson id so no caller can materialize a foreign lesson's comment.</summary>
    private async Task<LessonCommentDto> BuildDtoAsync(Guid lessonId, Guid commentId, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var row = await comments.Query()
            .Where(c => c.Id == commentId && c.LessonId == lessonId)
            .Select(c => new
            {
                c.Id, c.LessonId, c.ParentCommentId, c.AuthorUserId, c.AuthorIsStaff, c.Body, c.CreatedAtUtc,
                Author = users.Query().Where(u => u.Id == c.AuthorUserId)
                    .Select(u => new { Name = u.FirstName + " " + u.LastName, NameAr = (u.FirstNameAr + " " + u.LastNameAr).Trim() })
                    .FirstOrDefault(),
                Reactions = c.Reactions.Select(r => new { r.Emoji, r.UserId }).ToList(),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(LessonComment), commentId);

        return new LessonCommentDto(
            row.Id, row.LessonId, row.ParentCommentId, row.AuthorUserId,
            row.Author?.Name ?? "", string.IsNullOrWhiteSpace(row.Author?.NameAr) ? null : row.Author.NameAr, row.AuthorIsStaff,
            row.Body, row.CreatedAtUtc,
            Summarize(row.Reactions.Select(x => (x.Emoji, x.UserId)), userId),
            row.AuthorUserId == userId || IsStaff);
    }

    private static IReadOnlyList<LessonCommentReactionSummaryDto> Summarize(
        IEnumerable<(string Emoji, Guid UserId)> raw, Guid currentUserId) =>
        raw.GroupBy(r => r.Emoji)
            .Select(g => new LessonCommentReactionSummaryDto(
                g.Key, g.Count(), g.Any(r => r.UserId == currentUserId)))
            .OrderByDescending(s => s.Count).ThenBy(s => s.Emoji)
            .ToList();
}

public sealed class AddLessonCommentRequestValidator : AbstractValidator<AddLessonCommentRequest>
{
    public AddLessonCommentRequestValidator()
    {
        RuleFor(x => x.Body)
            .Must(b => !string.IsNullOrWhiteSpace(b))
            .WithMessage(ValidationMessages.L("The comment cannot be empty.", "لا يمكن إضافة تعليق فارغ."))
            .MaximumLength(2000)
            .WithMessage(ValidationMessages.L("The comment is too long (2000 characters max).", "التعليق طويل جدًا (الحد الأقصى 2000 حرف)."));
    }
}

public sealed class SetReactionRequestValidator : AbstractValidator<SetReactionRequest>
{
    public SetReactionRequestValidator()
    {
        RuleFor(x => x.Emoji)
            .Must(e => LessonCommentService.AllowedEmojis.Contains(e))
            .WithMessage(ValidationMessages.L("Unsupported reaction.", "تفاعل غير مدعوم."));
    }
}
