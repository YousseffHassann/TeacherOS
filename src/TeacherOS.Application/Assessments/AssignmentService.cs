using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Assessments;

public sealed record AssignmentPayload(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    string? Instructions,
    DateTime? DueDateUtc,
    decimal MaxScore,
    AssessmentStatus Status,
    // The topic the whole score counts toward on the mastery map (see TopicRef).
    Guid? TopicId = null,
    string? TopicName = null);

public sealed record AssignmentListItemDto(
    Guid Id, string Title, string CourseTitle, string? GroupName,
    DateTime? DueDateUtc, decimal MaxScore, AssessmentStatus Status,
    int SubmittedCount, int GradedCount);

public sealed record AssignmentDto(
    Guid Id, Guid CourseId, string CourseTitle, Guid? GroupId, string? GroupName,
    string Title, string? Instructions, DateTime? DueDateUtc, decimal MaxScore, AssessmentStatus Status,
    Guid? TopicId = null, string? TopicName = null);

/// <param name="TextAnswer">May be blank when the student answered with photos instead.</param>
public sealed record SubmitAssignmentRequest(string? TextAnswer);

public sealed record GradeSubmissionRequest(decimal Score, string? Feedback);

/// <summary>One roster row on the grading screen: every targeted student, submitted or not.</summary>
public sealed record SubmissionRosterEntry(
    Guid StudentId, string StudentName, string? StudentNameAr, Guid? SubmissionId,
    DateTime? SubmittedAtUtc, SubmissionStatus? Status, string? TextAnswer,
    decimal? Score, string? Feedback,
    /// <summary>Photos handed in with the answer; empty until the student has submitted.</summary>
    IReadOnlyList<AnswerPhotoDto> AnswerPhotos);

public interface IAssignmentService
{
    Task<PagedResult<AssignmentListItemDto>> GetPagedAsync(int page, int pageSize, Guid? courseId, Guid? groupId, CancellationToken ct = default);
    Task<AssignmentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<AssignmentDto> CreateAsync(AssignmentPayload payload, CancellationToken ct = default);
    Task<AssignmentDto> UpdateAsync(Guid id, AssignmentPayload payload, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<SubmissionRosterEntry>> GetSubmissionsAsync(Guid assignmentId, CancellationToken ct = default);
    Task GradeAsync(Guid assignmentId, Guid studentId, GradeSubmissionRequest request, CancellationToken ct = default);

    /// <summary>Student endpoint: submit (or resubmit before grading) an answer — text, photos
    /// attached beforehand, or both.</summary>
    Task SubmitAsync(Guid assignmentId, SubmitAssignmentRequest request, CancellationToken ct = default);

    /// <summary>Student: attach a photo (a page of written homework) to their answer. Allowed
    /// before submitting and until the submission is graded.</summary>
    Task<AnswerPhotoDto> AddAnswerPhotoAsync(Guid assignmentId, FileUpload upload, CancellationToken ct = default);
    Task RemoveAnswerPhotoAsync(Guid assignmentId, Guid photoId, CancellationToken ct = default);
}

public sealed class AssignmentService(
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<Course> courses,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    ITopicService topicService,
    AnswerPhotoStore answerPhotos,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<AssignmentPayload> validator) : IAssignmentService
{
    public async Task<PagedResult<AssignmentListItemDto>> GetPagedAsync(
        int page, int pageSize, Guid? courseId, Guid? groupId, CancellationToken ct = default)
    {
        var query = assignments.Query();
        if (courseId is not null) query = query.Where(a => a.CourseId == courseId);
        if (groupId is not null) query = query.Where(a => a.GroupId == groupId);

        return await query
            .OrderByDescending(a => a.DueDateUtc ?? a.CreatedAtUtc)
            .Select(a => new AssignmentListItemDto(
                a.Id, a.Title, a.Course!.Title, a.Group!.Name,
                a.DueDateUtc, a.MaxScore, a.Status,
                a.Submissions.Count,
                a.Submissions.Count(s => s.Score != null)))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<AssignmentDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await assignments.Query()
            .Where(a => a.Id == id)
            .Select(a => new AssignmentDto(
                a.Id, a.CourseId, a.Course!.Title, a.GroupId, a.Group!.Name,
                a.Title, a.Instructions, a.DueDateUtc, a.MaxScore, a.Status,
                a.TopicId, a.Topic != null ? a.Topic.Name : null))
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(nameof(Assignment), id);

    public async Task<AssignmentDto> CreateAsync(AssignmentPayload payload, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(payload, ct);
        _ = await courses.GetByIdAsync(payload.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), payload.CourseId);

        var assignment = new Assignment
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            CourseId = payload.CourseId,
            GroupId = payload.GroupId,
            Title = payload.Title.Trim(),
            Instructions = payload.Instructions,
            DueDateUtc = payload.DueDateUtc,
            MaxScore = payload.MaxScore,
            Status = payload.Status,
            TopicId = await ResolveTopicAsync(payload.CourseId, payload, ct)
        };
        await assignments.AddAsync(assignment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(assignment.Id, ct);
    }

    public async Task<AssignmentDto> UpdateAsync(Guid id, AssignmentPayload payload, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(payload, ct);
        var assignment = await assignments.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Assignment), id);

        assignment.GroupId = payload.GroupId;
        assignment.Title = payload.Title.Trim();
        assignment.Instructions = payload.Instructions;
        assignment.DueDateUtc = payload.DueDateUtc;
        assignment.MaxScore = payload.MaxScore;
        assignment.Status = payload.Status;
        assignment.TopicId = await ResolveTopicAsync(assignment.CourseId, payload, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    private async Task<Guid?> ResolveTopicAsync(Guid courseId, AssignmentPayload payload, CancellationToken ct) =>
        (await topicService.ResolveAsync(courseId, [new TopicRef(payload.TopicId, payload.TopicName)], ct))[0];

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var assignment = await assignments.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Assignment), id);
        assignments.Remove(assignment);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SubmissionRosterEntry>> GetSubmissionsAsync(Guid assignmentId, CancellationToken ct = default)
    {
        var assignment = await assignments.GetByIdAsync(assignmentId, ct)
            ?? throw new NotFoundException(nameof(Assignment), assignmentId);

        var targeted = await TargetedStudentsQuery(assignment)
            .Select(s => new { s.Id, Name = s.FirstName + " " + s.LastName, NameAr = s.FirstNameAr + " " + s.LastNameAr })
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        var submitted = await submissions.Query()
            .Where(s => s.AssignmentId == assignmentId)
            .ToDictionaryAsync(s => s.StudentId, ct);
        var photos = await answerPhotos.ForAssignmentAsync(assignmentId, ct);

        // Photos of a student who has not submitted are still a draft — theirs alone.
        return targeted.Select(s => submitted.TryGetValue(s.Id, out var sub)
                ? new SubmissionRosterEntry(s.Id, s.Name, s.NameAr, sub.Id, sub.SubmittedAtUtc, sub.Status,
                    sub.TextAnswer, sub.Score, sub.Feedback, photos[s.Id].ToList())
                : new SubmissionRosterEntry(s.Id, s.Name, s.NameAr, null, null, null, null, null, null, []))
            .ToList();
    }

    public async Task GradeAsync(Guid assignmentId, Guid studentId, GradeSubmissionRequest request, CancellationToken ct = default)
    {
        var assignment = await assignments.GetByIdAsync(assignmentId, ct)
            ?? throw new NotFoundException(nameof(Assignment), assignmentId);
        if (request.Score < 0 || request.Score > assignment.MaxScore)
            throw new ConflictException(ValidationMessages.L($"Score must be between 0 and {assignment.MaxScore}.", $"يجب أن تكون الدرجة بين 0 و{assignment.MaxScore}."));

        var submission = await submissions.Query()
            .FirstOrDefaultAsync(s => s.AssignmentId == assignmentId && s.StudentId == studentId, ct)
            ?? throw new NotFoundException("Submission", studentId);

        submission.Score = request.Score;
        submission.Feedback = request.Feedback;
        submission.GradedAtUtc = clock.UtcNow;
        submission.GradedByUserId = currentUser.UserId;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task SubmitAsync(Guid assignmentId, SubmitAssignmentRequest request, CancellationToken ct = default)
    {
        var (assignment, student, existing) = await RequireOpenHomeworkAsync(assignmentId, ct);

        // Photos are an answer too: only a submission with neither text nor photos is empty.
        var text = string.IsNullOrWhiteSpace(request.TextAnswer) ? null : request.TextAnswer;
        if (text is null && !await answerPhotos.AnyForHomeworkAsync(assignmentId, student.Id, ct))
            throw new ConflictException(ValidationMessages.L("The answer must not be empty.", "الإجابة لا يمكن أن تكون فارغة."));

        var now = clock.UtcNow;
        var status = assignment.DueDateUtc is { } due && now > due
            ? SubmissionStatus.Late
            : SubmissionStatus.Submitted;

        if (existing is not null)
        {
            existing.TextAnswer = text;
            existing.SubmittedAtUtc = now;
            existing.Status = status;
        }
        else
        {
            await submissions.AddAsync(new AssignmentSubmission
            {
                AssignmentId = assignmentId,
                StudentId = student.Id,
                TextAnswer = text,
                SubmittedAtUtc = now,
                Status = status
            }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<AnswerPhotoDto> AddAnswerPhotoAsync(Guid assignmentId, FileUpload upload, CancellationToken ct = default)
    {
        var (assignment, student, _) = await RequireOpenHomeworkAsync(assignmentId, ct);
        return await answerPhotos.AddAsync(
            assignment.TenantId, student.Id, AnswerPhotoOwner.Homework(assignmentId),
            upload, AnswerPhotoStore.MaxPerAssignment, ct);
    }

    public async Task RemoveAnswerPhotoAsync(Guid assignmentId, Guid photoId, CancellationToken ct = default)
    {
        var (_, student, _) = await RequireOpenHomeworkAsync(assignmentId, ct);
        var photo = await answerPhotos.FindInHomeworkAsync(photoId, assignmentId, student.Id, ct)
            ?? throw new NotFoundException(nameof(AnswerPhoto), photoId);
        await answerPhotos.RemoveAsync(photo, ct);
    }

    /// <summary>
    /// The signed-in student working on a homework they may still change: the assignment is
    /// published, they are in its group, and their submission (if any) has not been graded.
    /// Submitting and editing the answer's photos share this one gate.
    /// </summary>
    private async Task<(Assignment Assignment, Student Student, AssignmentSubmission? Submission)> RequireOpenHomeworkAsync(
        Guid assignmentId, CancellationToken ct)
    {
        var assignment = await assignments.GetByIdAsync(assignmentId, ct)
            ?? throw new NotFoundException(nameof(Assignment), assignmentId);
        if (assignment.Status != AssessmentStatus.Published)
            throw new ForbiddenAccessException(ValidationMessages.L("This assignment is not accepting submissions.", "هذا الواجب لا يقبل التسليم حاليًا."));

        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        var targeted = await TargetedStudentsQuery(assignment).AnyAsync(s => s.Id == student.Id, ct);
        if (!targeted)
            throw new ForbiddenAccessException(ValidationMessages.L("You are not enrolled in this assignment's group.", "أنت غير مسجّل في مجموعة هذا الواجب."));

        var submission = await submissions.Query()
            .FirstOrDefaultAsync(s => s.AssignmentId == assignmentId && s.StudentId == student.Id, ct);
        if (submission?.Score is not null)
            throw new ConflictException(ValidationMessages.L("This submission has already been graded.", "تم تصحيح هذا التسليم بالفعل."));

        return (assignment, student, submission);
    }

    /// <summary>Students targeted by an assignment: the group's active roster, or the whole course.</summary>
    private IQueryable<Student> TargetedStudentsQuery(Assignment assignment) =>
        enrollments.Query()
            .Where(e => e.Status == GroupStudentStatus.Active &&
                (assignment.GroupId == null
                    ? e.Group!.CourseId == assignment.CourseId
                    : e.GroupId == assignment.GroupId))
            .Select(e => e.Student!)
            .Distinct();
}

public sealed class AssignmentPayloadValidator : AbstractValidator<AssignmentPayload>
{
    public AssignmentPayloadValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Instructions).MaximumLength(4000);
        RuleFor(x => x.MaxScore).GreaterThan(0).LessThanOrEqualTo(1000);
    }
}
