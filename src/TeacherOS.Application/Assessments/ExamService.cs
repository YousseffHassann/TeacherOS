using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;

namespace TeacherOS.Application.Assessments;

public sealed record ExamOptionPayload(string OptionText, bool IsCorrect);

public sealed record ExamQuestionPayload(
    QuestionType QuestionType,
    string QuestionText,
    decimal Points,
    string? CorrectAnswer,
    string? Explanation,
    IReadOnlyList<ExamOptionPayload> Options);

public sealed record ExamPayload(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    string? Description,
    int DurationMinutes,
    DateTime? AvailableFromUtc,
    DateTime? AvailableToUtc,
    AssessmentStatus Status,
    IReadOnlyList<ExamQuestionPayload> Questions,
    // Linking a lesson makes this exam its quiz: later lessons stay locked until PassPercent is reached.
    Guid? LessonId = null,
    decimal? PassPercent = null);

public sealed record ExamOptionDto(Guid Id, string OptionText, bool IsCorrect, int SortOrder);

public sealed record ExamQuestionDto(
    Guid Id, QuestionType QuestionType, string QuestionText, decimal Points, int SortOrder,
    string? CorrectAnswer, string? Explanation, IReadOnlyList<ExamOptionDto> Options);

public sealed record ExamDto(
    Guid Id, Guid CourseId, string CourseTitle, Guid? GroupId, string? GroupName,
    string Title, string? Description, int DurationMinutes,
    DateTime? AvailableFromUtc, DateTime? AvailableToUtc, AssessmentStatus Status,
    decimal MaxScore, IReadOnlyList<ExamQuestionDto> Questions,
    Guid? LessonId, string? LessonTitle, decimal PassPercent);

public sealed record ExamListItemDto(
    Guid Id, string Title, string CourseTitle, string? GroupName,
    DateTime? AvailableFromUtc, DateTime? AvailableToUtc, AssessmentStatus Status,
    int QuestionCount, decimal MaxScore, int AttemptCount,
    string? LessonTitle);

public interface IExamService
{
    Task<PagedResult<ExamListItemDto>> GetPagedAsync(int page, int pageSize, Guid? courseId, CancellationToken ct = default);
    /// <summary>Teacher view: includes correct answers.</summary>
    Task<ExamDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<ExamDto> CreateAsync(ExamPayload payload, CancellationToken ct = default);
    Task<ExamDto> UpdateAsync(Guid id, ExamPayload payload, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public sealed class ExamService(
    IRepository<Exam> exams,
    IRepository<ExamQuestion> questions,
    IRepository<Course> courses,
    IRepository<Domain.Lessons.Lesson> lessons,
    IRepository<ExamAttempt> attempts,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<ExamPayload> validator) : IExamService
{
    public async Task<PagedResult<ExamListItemDto>> GetPagedAsync(
        int page, int pageSize, Guid? courseId, CancellationToken ct = default)
    {
        var query = exams.Query();
        if (courseId is not null) query = query.Where(e => e.CourseId == courseId);

        return await query
            .OrderByDescending(e => e.AvailableFromUtc ?? e.CreatedAtUtc)
            .Select(e => new ExamListItemDto(
                e.Id, e.Title, e.Course!.Title, e.Group!.Name,
                e.AvailableFromUtc, e.AvailableToUtc, e.Status,
                e.Questions.Count, e.Questions.Sum(q => q.Points), e.Attempts.Count,
                e.Lesson!.Title))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<ExamDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Course)
            .Include(e => e.Group)
            .Include(e => e.Lesson)
            .Include(e => e.Questions.OrderBy(q => q.SortOrder))
            .ThenInclude(q => q.Options.OrderBy(o => o.SortOrder))
            .FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new NotFoundException(nameof(Exam), id);
        return ToDto(exam);
    }

    public async Task<ExamDto> CreateAsync(ExamPayload payload, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(payload, ct);
        _ = await courses.GetByIdAsync(payload.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), payload.CourseId);
        await EnsureLessonBelongsToCourseAsync(payload.LessonId, payload.CourseId, ct);

        var exam = new Exam
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            CourseId = payload.CourseId,
            GroupId = payload.GroupId,
            LessonId = payload.LessonId,
            Title = payload.Title.Trim(),
            Description = payload.Description,
            DurationMinutes = payload.DurationMinutes,
            AvailableFromUtc = payload.AvailableFromUtc,
            AvailableToUtc = payload.AvailableToUtc,
            Status = payload.Status,
            PassPercent = payload.PassPercent ?? 50
        };
        ApplyQuestions(exam, payload.Questions);
        await exams.AddAsync(exam, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(exam.Id, ct);
    }

    public async Task<ExamDto> UpdateAsync(Guid id, ExamPayload payload, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(payload, ct);

        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new NotFoundException(nameof(Exam), id);

        // Question edits are frozen once someone has attempted the exam — grades must stay consistent.
        var hasAttempts = await attempts.Query().AnyAsync(a => a.ExamId == id, ct);
        if (hasAttempts && payload.Questions.Count > 0)
            throw new ConflictException(ValidationMessages.L("Questions cannot be changed after students have started the exam.", "لا يمكن تعديل الأسئلة بعد أن بدأ الطلاب الامتحان."));

        await EnsureLessonBelongsToCourseAsync(payload.LessonId, exam.CourseId, ct);

        exam.GroupId = payload.GroupId;
        exam.LessonId = payload.LessonId;
        exam.Title = payload.Title.Trim();
        exam.Description = payload.Description;
        exam.DurationMinutes = payload.DurationMinutes;
        exam.AvailableFromUtc = payload.AvailableFromUtc;
        exam.AvailableToUtc = payload.AvailableToUtc;
        exam.Status = payload.Status;
        exam.PassPercent = payload.PassPercent ?? exam.PassPercent;

        if (!hasAttempts)
        {
            foreach (var question in exam.Questions.ToList())
                questions.Remove(question);
            exam.Questions.Clear();
            ApplyQuestions(exam, payload.Questions);

            // The new entities carry client-generated ids, so navigation discovery
            // on the tracked exam would mark them Modified (an UPDATE hitting 0
            // rows → DbUpdateConcurrencyException). Explicit adds mark each new
            // question and its options as inserts.
            foreach (var question in exam.Questions)
                await questions.AddAsync(question, ct);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var exam = await exams.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Exam), id);
        var hasAttempts = await attempts.Query().AnyAsync(a => a.ExamId == id, ct);
        if (hasAttempts)
            throw new ConflictException(ValidationMessages.L("Exams with attempts cannot be deleted; close them instead.", "لا يمكن حذف امتحان له محاولات؛ أغلقه بدلًا من ذلك."));
        exams.Remove(exam);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private static void ApplyQuestions(Exam exam, IReadOnlyList<ExamQuestionPayload> payloads)
    {
        var order = 0;
        foreach (var q in payloads)
        {
            var question = new ExamQuestion
            {
                ExamId = exam.Id,
                QuestionType = q.QuestionType,
                QuestionText = q.QuestionText.Trim(),
                Points = q.Points,
                SortOrder = ++order,
                CorrectAnswer = q.QuestionType == QuestionType.TrueFalse
                    ? q.CorrectAnswer?.Trim().ToLowerInvariant()
                    : q.CorrectAnswer?.Trim(),
                Explanation = q.Explanation
            };
            var optionOrder = 0;
            foreach (var o in q.Options)
            {
                question.Options.Add(new ExamOption
                {
                    ExamQuestionId = question.Id,
                    OptionText = o.OptionText.Trim(),
                    IsCorrect = o.IsCorrect,
                    SortOrder = ++optionOrder
                });
            }
            exam.Questions.Add(question);
        }
    }

    private async Task EnsureLessonBelongsToCourseAsync(Guid? lessonId, Guid courseId, CancellationToken ct)
    {
        if (lessonId is not { } id) return;
        var ok = await lessons.Query().AnyAsync(l => l.Id == id && l.CourseId == courseId, ct);
        if (!ok)
            throw new ConflictException(ValidationMessages.L(
                "The linked lesson must belong to the exam's course.",
                "يجب أن يكون الدرس المرتبط تابعًا لكورس الامتحان."));
    }

    private static ExamDto ToDto(Exam e) => new(
        e.Id, e.CourseId, e.Course!.Title, e.GroupId, e.Group?.Name,
        e.Title, e.Description, e.DurationMinutes,
        e.AvailableFromUtc, e.AvailableToUtc, e.Status,
        e.Questions.Sum(q => q.Points),
        e.Questions.OrderBy(q => q.SortOrder).Select(q => new ExamQuestionDto(
            q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
            q.CorrectAnswer, q.Explanation,
            q.Options.OrderBy(o => o.SortOrder)
                .Select(o => new ExamOptionDto(o.Id, o.OptionText, o.IsCorrect, o.SortOrder))
                .ToList())).ToList(),
        e.LessonId, e.Lesson?.Title, e.PassPercent);
}

public sealed class ExamPayloadValidator : AbstractValidator<ExamPayload>
{
    public ExamPayloadValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(1, 600);
        RuleFor(x => x.PassPercent)
            .InclusiveBetween(1, 100)
            .When(x => x.PassPercent is not null)
            .WithMessage(_ => ValidationMessages.L(
                "The passing percentage must be between 1 and 100.",
                "يجب أن تكون نسبة النجاح بين 1 و100."));
        RuleFor(x => x.AvailableToUtc)
            .GreaterThan(x => x.AvailableFromUtc!.Value)
            .When(x => x.AvailableFromUtc is not null && x.AvailableToUtc is not null)
            .WithMessage(_ => ValidationMessages.L(
                "The availability window must end after it starts.",
                "يجب أن تنتهي فترة الإتاحة بعد بدايتها."));
        RuleForEach(x => x.Questions).ChildRules(question =>
        {
            question.RuleFor(q => q.QuestionText).NotEmpty().MaximumLength(4000);
            question.RuleFor(q => q.Points).GreaterThan(0).LessThanOrEqualTo(1000);
            question.RuleFor(q => q.Options)
                .Must(o => o.Count >= 2)
                .When(q => q.QuestionType == QuestionType.Mcq)
                .WithMessage(_ => ValidationMessages.L(
                    "MCQ questions need at least two options.",
                    "أسئلة الاختيار من متعدد تحتاج خيارين على الأقل."));
            question.RuleFor(q => q.Options)
                .Must(o => o.Count(x => x.IsCorrect) == 1)
                .When(q => q.QuestionType == QuestionType.Mcq)
                .WithMessage(_ => ValidationMessages.L(
                    "MCQ questions need exactly one correct option.",
                    "أسئلة الاختيار من متعدد تحتاج إجابة صحيحة واحدة فقط."));
            question.RuleFor(q => q.CorrectAnswer)
                .Must(a => a != null && (a.Trim().ToLowerInvariant() is "true" or "false"))
                .When(q => q.QuestionType == QuestionType.TrueFalse)
                .WithMessage(_ => ValidationMessages.L(
                    "True/False questions need a correct answer of 'true' or 'false'.",
                    "أسئلة الصح والخطأ تحتاج تحديد الإجابة الصحيحة: صح أو خطأ."));
        });
    }
}
