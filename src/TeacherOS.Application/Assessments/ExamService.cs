using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;

namespace TeacherOS.Application.Assessments;

/// <summary>
/// An MCQ choice, an Ordering item (payload order = the correct sequence) or a Labeling entry:
/// with <paramref name="PinX"/>/<paramref name="PinY"/> (percent of the image) it is a pin whose
/// text is its name; without them it is a distractor in the word bank.
/// </summary>
public sealed record ExamOptionPayload(string OptionText, bool IsCorrect, decimal? PinX = null, decimal? PinY = null);

/// <summary>
/// <paramref name="ImageIds"/> reference figures to snapshot onto the question: either this
/// exam's own <see cref="ExamQuestionImage"/> ids (the edit-form echo) or bank
/// <see cref="Domain.QuestionBank.QuestionImage"/> ids (generation / attach). Defaults to null
/// because the payload is also built by the AI generator and older clients without images.
/// </summary>
public sealed record ExamQuestionPayload(
    QuestionType QuestionType,
    string QuestionText,
    decimal Points,
    string? CorrectAnswer,
    string? Explanation,
    IReadOnlyList<ExamOptionPayload> Options,
    IReadOnlyList<Guid>? ImageIds = null,
    /// <summary>Labeling only: students type each pin's name instead of picking from the word bank.</summary>
    bool TypedLabels = false,
    /// <summary>The question's topic (see <see cref="TopicRef"/>): an existing topic's id, or a
    /// name found or created under the course's subject.</summary>
    Guid? TopicId = null,
    string? TopicName = null);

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
    decimal? PassPercent = null,
    // Only with an extended closing time: students who already submitted may take the exam once more.
    bool GrantRetakes = false);

public sealed record ExamOptionDto(
    Guid Id, string OptionText, bool IsCorrect, int SortOrder, decimal? PinX = null, decimal? PinY = null);

public sealed record ExamQuestionDto(
    Guid Id, QuestionType QuestionType, string QuestionText, decimal Points, int SortOrder,
    string? CorrectAnswer, string? Explanation, IReadOnlyList<ExamOptionDto> Options,
    IReadOnlyList<QuestionImageDto> Images, bool TypedLabels = false,
    Guid? TopicId = null, string? TopicName = null);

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

    /// <summary>Uploads a figure (circuit, diagram, anatomy…) directly onto a saved exam
    /// question. Frozen once the exam has attempts, like every other question edit.</summary>
    Task<QuestionImageDto> AddQuestionImageAsync(Guid examId, Guid questionId, FileUpload upload, string? caption, CancellationToken ct = default);

    /// <summary>Resolves an exam-image stream request authorized by a token (img elements can't send JWTs).</summary>
    Task<ResourceStream> OpenQuestionImageStreamAsync(Guid imageId, string token, CancellationToken ct = default);

    /// <summary>
    /// Sets (or clears) the model answer of an essay question. Unlike every other question
    /// edit this is allowed after students have attempted the exam: the model answer is
    /// never shown during the exam, so it cannot change what anyone answered against — it
    /// only decides whether the AI can grade the essays already submitted.
    /// </summary>
    Task<ExamQuestionDto> SetModelAnswerAsync(Guid examId, Guid questionId, string? modelAnswer, CancellationToken ct = default);

    /// <summary>
    /// Retags questions with topics. Like the model answer this stays open after students have
    /// attempted the exam: they never see the topic, so it only changes where their answers
    /// count on the mastery map. That is what lets a teacher tag last term's exams.
    /// </summary>
    Task<ExamDto> SetQuestionTopicsAsync(Guid examId, SetQuestionTopicsRequest request, CancellationToken ct = default);
}

public sealed record SetModelAnswerRequest(string? ModelAnswer);

public sealed class ExamService(
    IRepository<Exam> exams,
    IRepository<ExamQuestion> questions,
    IRepository<ExamQuestionImage> questionImages,
    IRepository<Course> courses,
    IRepository<Domain.Lessons.Lesson> lessons,
    IRepository<ExamAttempt> attempts,
    IRepository<Domain.QuestionBank.Question> bankQuestions,
    ITopicService topicService,
    QuestionImageFileCleaner imageFileCleaner,
    IFileStorage fileStorage,
    IStreamTokenService streamTokens,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<ExamPayload> validator,
    IClock clock,
    IOptions<AppOptions> appOptions) : IExamService
{
    // Same lifetime as lesson-file grants (App:LessonGrantHours, default 24h, floor 1h):
    // image URLs are re-issued on every exam/attempt fetch, so a longer window only lengthens
    // how long one already-rendered page keeps its images loading.
    private TimeSpan GrantLifetime => TimeSpan.FromHours(Math.Max(1, appOptions.Value.LessonGrantHours));

    private const int MaxImagesPerQuestion = 4;
    private const long MaxImageBytes = 5 * 1024 * 1024;
    private const int MaxImageCaption = 500;

    /// <summary>Allowed image types with their trusted content types (never the client's header).</summary>
    private static readonly Dictionary<string, string> ImageContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
            [".gif"] = "image/gif",
        };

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
            .Include(e => e.Questions.OrderBy(q => q.SortOrder))
            .ThenInclude(q => q.Images.OrderBy(i => i.SortOrder))
            .Include(e => e.Questions.OrderBy(q => q.SortOrder))
            .ThenInclude(q => q.Topic)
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
        // A new exam has no image rows of its own yet, so ids can only resolve to bank images.
        var resolvedImages = await ResolveImageIdsAsync(payload.Questions, [], ct);
        var topicIds = await ResolveTopicsAsync(payload.CourseId, payload.Questions, ct);
        ApplyQuestions(exam, payload.Questions, resolvedImages, topicIds);
        await exams.AddAsync(exam, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(exam.Id, ct);
    }

    public async Task<ExamDto> UpdateAsync(Guid id, ExamPayload payload, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(payload, ct);

        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .Include(e => e.Questions).ThenInclude(q => q.Images)
            .FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new NotFoundException(nameof(Exam), id);

        // Question edits are frozen once someone has attempted the exam — grades must stay consistent.
        var hasAttempts = await attempts.Query().AnyAsync(a => a.ExamId == id, ct);
        if (hasAttempts && payload.Questions.Count > 0)
            throw new ConflictException(ValidationMessages.L("Questions cannot be changed after students have started the exam.", "لا يمكن تعديل الأسئلة بعد أن بدأ الطلاب الامتحان."));

        await EnsureLessonBelongsToCourseAsync(payload.LessonId, exam.CourseId, ct);

        // Judged against the exam as it stands, before any of the new values are applied.
        var now = clock.UtcNow;
        var extended = exam.IsExtendedBy(payload.AvailableToUtc, now);
        if (payload.GrantRetakes && !extended)
            throw new ConflictException(ValidationMessages.L(
                "Retakes can only be granted while extending the exam's end date.",
                "يمكن السماح بإعادة الامتحان فقط عند تمديد موعد انتهائه."));
        if (extended && hasAttempts)
            await ReopenAttemptsAsync(exam, payload.GrantRetakes, now, ct);

        exam.GroupId = payload.GroupId;
        exam.LessonId = payload.LessonId;
        exam.Title = payload.Title.Trim();
        exam.Description = payload.Description;
        exam.DurationMinutes = payload.DurationMinutes;
        exam.AvailableFromUtc = payload.AvailableFromUtc;
        exam.AvailableToUtc = payload.AvailableToUtc;
        exam.Status = payload.Status;
        exam.PassPercent = payload.PassPercent ?? exam.PassPercent;

        var droppedImagePaths = new List<string>();
        if (!hasAttempts)
        {
            // Snapshot BEFORE the delete/recreate: payload ImageIds may echo these rows (the
            // edit form round-trips the exam's own image ids), and any path the new payload no
            // longer references must be ref-count-deleted after the save.
            var priorImages = exam.Questions.SelectMany(q => q.Images).ToList();
            droppedImagePaths = priorImages.Select(i => i.StoragePath).Distinct().ToList();
            var resolvedImages = await ResolveImageIdsAsync(payload.Questions, priorImages, ct);
            var topicIds = await ResolveTopicsAsync(exam.CourseId, payload.Questions, ct);

            foreach (var question in exam.Questions.ToList())
                questions.Remove(question);
            exam.Questions.Clear();
            ApplyQuestions(exam, payload.Questions, resolvedImages, topicIds);

            // The new entities carry client-generated ids, so navigation discovery
            // on the tracked exam would mark them Modified (an UPDATE hitting 0
            // rows → DbUpdateConcurrencyException). Explicit adds mark each new
            // question and its options (and image rows) as inserts.
            foreach (var question in exam.Questions)
                await questions.AddAsync(question, ct);
        }

        await unitOfWork.SaveChangesAsync(ct);

        // Only after the replacement rows are committed can dropped figures' files go — and
        // only those no bank or exam image row references any more (files are shared copies).
        foreach (var path in droppedImagePaths)
            await imageFileCleaner.DeleteFileIfUnreferencedAsync(path, ct);

        return await GetByIdAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var exam = await exams.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Exam), id);
        var hasAttempts = await attempts.Query().AnyAsync(a => a.ExamId == id, ct);
        if (hasAttempts)
            throw new ConflictException(ValidationMessages.L("Exams with attempts cannot be deleted; close them instead.", "لا يمكن حذف امتحان له محاولات؛ أغلقه بدلًا من ذلك."));

        // The exam itself is soft-deleted, so its question rows survive — but nothing can ever
        // show them again. Remove the image rows for real so their files stop being pinned and
        // the ref-counted cleanup below can reclaim any that no other row still shares.
        var imageRows = await questionImages.Query()
            .Where(i => i.ExamQuestion!.ExamId == id)
            .ToListAsync(ct);
        foreach (var row in imageRows)
            questionImages.Remove(row);

        exams.Remove(exam);
        await unitOfWork.SaveChangesAsync(ct);

        foreach (var path in imageRows.Select(i => i.StoragePath).Distinct())
            await imageFileCleaner.DeleteFileIfUnreferencedAsync(path, ct);
    }

    public async Task<QuestionImageDto> AddQuestionImageAsync(
        Guid examId, Guid questionId, FileUpload upload, string? caption, CancellationToken ct = default)
    {
        // ExamQuestion is not tenant-owned: the tenant-filtered exam query is the authorization
        // here, and the question must belong to that exam.
        if (!await exams.Query().AnyAsync(e => e.Id == examId, ct))
            throw new NotFoundException(nameof(Exam), examId);
        var question = await questions.Query()
            .Include(q => q.Images)
            .FirstOrDefaultAsync(q => q.Id == questionId && q.ExamId == examId, ct)
            ?? throw new NotFoundException(nameof(ExamQuestion), questionId);

        // A new figure changes what students answer against — frozen with the rest of the
        // question once anyone has attempted the exam (same rule as UpdateAsync).
        if (await attempts.Query().AnyAsync(a => a.ExamId == examId, ct))
            throw new ConflictException(ValidationMessages.L(
                "Questions cannot be changed after students have started the exam.",
                "لا يمكن تعديل الأسئلة بعد أن بدأ الطلاب الامتحان."));

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !ImageContentTypes.ContainsKey(extension))
            throw new ConflictException(ValidationMessages.L(
                $"File type '{extension}' is not allowed for question images.",
                $"نوع الملف '{extension}' غير مسموح به في صور الأسئلة."));
        if (upload.Length <= 0 || upload.Length > MaxImageBytes)
            throw new ConflictException(ValidationMessages.L(
                "Image is empty or exceeds the 5 MB limit.",
                "الصورة فارغة أو تتجاوز الحد الأقصى 5 ميجابايت."));
        if (question.Images.Count >= MaxImagesPerQuestion)
            throw new ConflictException(ValidationMessages.L(
                $"A question can have at most {MaxImagesPerQuestion} images.",
                $"يمكن أن يحمل السؤال {MaxImagesPerQuestion} صور كحد أقصى."));

        var trimmedCaption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        if (trimmedCaption is { Length: > MaxImageCaption })
            throw new ConflictException(ValidationMessages.L(
                $"The caption must be at most {MaxImageCaption} characters.",
                $"يجب ألا يتجاوز التعليق {MaxImageCaption} حرف."));

        var storedPath = await fileStorage.SaveAsync("question-images", extension, upload.Content, ct);

        var image = new ExamQuestionImage
        {
            ExamQuestionId = question.Id,
            StoragePath = storedPath,
            Caption = trimmedCaption,
            SortOrder = (question.Images.Count == 0 ? 0 : question.Images.Max(i => i.SortOrder)) + 1,
        };
        try
        {
            await questionImages.AddAsync(image, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            // The file is already on disk but no row references it; delete it so a failed
            // or cancelled save never leaks storage.
            fileStorage.Delete(storedPath);
            throw;
        }
        return BuildImageDto(image.Id, image.Caption, image.SortOrder);
    }

    public async Task<ExamQuestionDto> SetModelAnswerAsync(
        Guid examId, Guid questionId, string? modelAnswer, CancellationToken ct = default)
    {
        // ExamQuestion is not tenant-owned: the tenant-filtered exam query authorizes here.
        if (!await exams.Query().AnyAsync(e => e.Id == examId, ct))
            throw new NotFoundException(nameof(Exam), examId);
        var question = await questions.Query()
            .Include(q => q.Options.OrderBy(o => o.SortOrder))
            .Include(q => q.Images.OrderBy(i => i.SortOrder))
            .Include(q => q.Topic)
            .FirstOrDefaultAsync(q => q.Id == questionId && q.ExamId == examId, ct)
            ?? throw new NotFoundException(nameof(ExamQuestion), questionId);

        if (question.QuestionType != QuestionType.Essay)
            throw new ConflictException(ValidationMessages.L(
                "Only essay questions take a model answer.",
                "الإجابة النموذجية متاحة للأسئلة المقالية فقط."));

        var trimmed = string.IsNullOrWhiteSpace(modelAnswer) ? null : modelAnswer.Trim();
        if (trimmed is { Length: > MaxModelAnswerLength })
            throw new ConflictException(ValidationMessages.L(
                $"The model answer must be at most {MaxModelAnswerLength} characters.",
                $"يجب ألا تتجاوز الإجابة النموذجية {MaxModelAnswerLength} حرف."));

        question.CorrectAnswer = trimmed;
        await unitOfWork.SaveChangesAsync(ct);
        return ToQuestionDto(question);
    }

    public async Task<ExamDto> SetQuestionTopicsAsync(
        Guid examId, SetQuestionTopicsRequest request, CancellationToken ct = default)
    {
        // ExamQuestion is not tenant-owned: the tenant-filtered exam query authorizes here.
        var exam = await exams.Query()
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var items = request.Items ?? [];
        var byId = exam.Questions.ToDictionary(q => q.Id);
        var unknown = items.FirstOrDefault(i => !byId.ContainsKey(i.QuestionId));
        if (unknown is not null)
            throw new NotFoundException(nameof(ExamQuestion), unknown.QuestionId);

        var topicIds = await topicService.ResolveAsync(
            exam.CourseId, items.Select(i => (TopicRef?)new TopicRef(i.TopicId, i.TopicName)).ToList(), ct);
        for (var i = 0; i < items.Count; i++)
            byId[items[i].QuestionId].TopicId = topicIds[i];

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(examId, ct);
    }

    private Task<IReadOnlyList<Guid?>> ResolveTopicsAsync(
        Guid courseId, IReadOnlyList<ExamQuestionPayload> payloads, CancellationToken ct) =>
        topicService.ResolveAsync(
            courseId, payloads.Select(p => (TopicRef?)new TopicRef(p.TopicId, p.TopicName)).ToList(), ct);

    private const int MaxModelAnswerLength = 4000;

    /// <summary>A payload image id resolved to the figure it snapshots (see <see cref="ResolveImageIdsAsync"/>).</summary>
    private sealed record ResolvedImage(string StoragePath, string? Caption);

    /// <summary>
    /// Resolves every payload ImageId server-side: an id must be either an
    /// <see cref="ExamQuestionImage"/> of THIS exam (<paramref name="ownImages"/>, the pre-update
    /// snapshot echoed back by the edit form) or a bank image whose parent question is visible
    /// through the tenant-filtered question query. Clients never send storage paths.
    /// </summary>
    private async Task<Dictionary<Guid, ResolvedImage>> ResolveImageIdsAsync(
        IReadOnlyList<ExamQuestionPayload> payloads,
        IReadOnlyList<ExamQuestionImage> ownImages,
        CancellationToken ct)
    {
        foreach (var payload in payloads)
        {
            if ((payload.ImageIds?.Distinct().Count() ?? 0) > MaxImagesPerQuestion)
                throw new ConflictException(ValidationMessages.L(
                    $"A question can have at most {MaxImagesPerQuestion} images.",
                    $"يمكن أن يحمل السؤال {MaxImagesPerQuestion} صور كحد أقصى."));
        }

        var ids = payloads.SelectMany(p => p.ImageIds ?? []).Distinct().ToList();
        var map = new Dictionary<Guid, ResolvedImage>();
        if (ids.Count == 0) return map;

        foreach (var own in ownImages)
            if (ids.Contains(own.Id))
                map[own.Id] = new ResolvedImage(own.StoragePath, own.Caption);

        var missing = ids.Where(id => !map.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            // Bank images are not tenant-owned; scoping flows through the tenant-filtered
            // parent question query, so another center's figures stay invisible here.
            var bankImages = await bankQuestions.Query()
                .SelectMany(q => q.Images)
                .Where(i => missing.Contains(i.Id))
                .Select(i => new { i.Id, i.StoragePath, i.Caption })
                .ToListAsync(ct);
            foreach (var bank in bankImages)
                map[bank.Id] = new ResolvedImage(bank.StoragePath, bank.Caption);
        }

        if (ids.Any(id => !map.ContainsKey(id)))
            throw new ConflictException(ValidationMessages.L(
                "A referenced question image was not found.",
                "لم يتم العثور على إحدى صور الأسئلة المشار إليها."));

        return map;
    }

    private static void ApplyQuestions(
        Exam exam, IReadOnlyList<ExamQuestionPayload> payloads,
        IReadOnlyDictionary<Guid, ResolvedImage> resolvedImages,
        IReadOnlyList<Guid?> topicIds)
    {
        var order = 0;
        foreach (var q in payloads)
        {
            var topicId = topicIds[order];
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
                Explanation = q.Explanation,
                TypedLabels = q.QuestionType == QuestionType.Labeling && q.TypedLabels,
                TopicId = topicId
            };
            var isLabeling = q.QuestionType == QuestionType.Labeling;
            var optionOrder = 0;
            foreach (var o in q.Options)
            {
                var isPin = isLabeling && o.PinX is not null && o.PinY is not null;
                // Typed labels have no word bank, so a distractor would never be seen.
                if (isLabeling && !isPin && q.TypedLabels) continue;
                question.Options.Add(new ExamOption
                {
                    ExamQuestionId = question.Id,
                    OptionText = o.OptionText.Trim(),
                    // Labeling: a pin's text IS the right answer; whatever else is a distractor.
                    IsCorrect = isLabeling ? isPin : o.IsCorrect,
                    SortOrder = ++optionOrder,
                    PinX = isPin ? o.PinX : null,
                    PinY = isPin ? o.PinY : null
                });
            }
            var imageOrder = 0;
            foreach (var imageId in (q.ImageIds ?? []).Distinct())
            {
                // Fresh snapshot rows copy the resolved path/caption; the FILE stays shared.
                var source = resolvedImages[imageId];
                question.Images.Add(new ExamQuestionImage
                {
                    ExamQuestionId = question.Id,
                    StoragePath = source.StoragePath,
                    Caption = source.Caption,
                    SortOrder = imageOrder++
                });
            }
            exam.Questions.Add(question);
        }
    }

    /// <summary>
    /// The teacher is pushing the closing time later. Every student whose latest attempt ran out
    /// of time unsubmitted gets to sit it again on a fresh clock; with
    /// <paramref name="grantRetakes"/>, every student who already submitted may take it once
    /// more. Attempts still running carry on and simply gain the extra time. Must run before the
    /// new closing time is applied: "ran out" means under the exam as it was.
    /// </summary>
    private async Task ReopenAttemptsAsync(Exam exam, bool grantRetakes, DateTime now, CancellationToken ct)
    {
        var latestPerStudent = (await attempts.Query()
                .Where(a => a.ExamId == exam.Id)
                .ToListAsync(ct))
            .GroupBy(a => a.StudentId)
            .Select(g => g.OrderByDescending(a => a.StartedAtUtc).First());

        foreach (var attempt in latestPerStudent)
        {
            var anotherGo = attempt.Status == AttemptStatus.InProgress
                ? attempt.HasTimedOut(exam.DurationMinutes, exam.AvailableToUtc, now)
                : grantRetakes;
            if (anotherGo) attempt.ReopenedAtUtc = now;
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

    public async Task<ResourceStream> OpenQuestionImageStreamAsync(Guid imageId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, imageId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Stream token is invalid.");

        // The token is the authorization here (img elements can't send JWTs), so the lookup
        // must ignore the per-request tenant filter and serve the stored file only.
        var image = await questionImages.Query().IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Id == imageId, ct)
            ?? throw new NotFoundException(nameof(ExamQuestionImage), imageId);

        if (!fileStorage.Exists(image.StoragePath))
            throw new NotFoundException(nameof(ExamQuestionImage), imageId);

        // Content type from the stored extension via the trusted map, never a client header.
        var contentType = ImageContentTypes.TryGetValue(Path.GetExtension(image.StoragePath), out var known)
            ? known
            : "application/octet-stream";

        return new ResourceStream(
            fileStorage.GetPhysicalPath(image.StoragePath),
            contentType,
            Path.GetFileName(image.StoragePath));
    }

    /// <summary>Builds the client-facing image DTO: id/caption/order plus a short-lived tokened
    /// stream URL — the storage path itself never appears in any DTO.</summary>
    private QuestionImageDto BuildImageDto(Guid imageId, string? caption, int sortOrder)
    {
        var token = streamTokens.Issue(imageId, currentUser.UserId ?? Guid.Empty, GrantLifetime);
        return new QuestionImageDto(
            imageId, caption, sortOrder,
            $"/api/v1/exams/question-images/{imageId}/stream?token={Uri.EscapeDataString(token)}");
    }

    private ExamDto ToDto(Exam e) => new(
        e.Id, e.CourseId, e.Course!.Title, e.GroupId, e.Group?.Name,
        e.Title, e.Description, e.DurationMinutes,
        e.AvailableFromUtc, e.AvailableToUtc, e.Status,
        e.Questions.Sum(q => q.Points),
        e.Questions.OrderBy(q => q.SortOrder).Select(ToQuestionDto).ToList(),
        e.LessonId, e.Lesson?.Title, e.PassPercent);

    private ExamQuestionDto ToQuestionDto(ExamQuestion q) => new(
        q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
        q.CorrectAnswer, q.Explanation,
        q.Options.OrderBy(o => o.SortOrder)
            .Select(o => new ExamOptionDto(o.Id, o.OptionText, o.IsCorrect, o.SortOrder, o.PinX, o.PinY))
            .ToList(),
        q.Images.OrderBy(i => i.SortOrder)
            .Select(i => BuildImageDto(i.Id, i.Caption, i.SortOrder))
            .ToList(),
        q.TypedLabels,
        q.TopicId, q.Topic?.Name);
}

public sealed class ExamPayloadValidator : AbstractValidator<ExamPayload>
{
    private const int MaxOrderingItems = 12;
    private const int MaxPins = 20;

    private static bool IsPin(ExamOptionPayload option) => option.PinX is not null && option.PinY is not null;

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
            // Essay model answers are marking guides and may run long; the column allows 4000.
            question.RuleFor(q => q.CorrectAnswer).MaximumLength(4000);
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

            question.RuleForEach(q => q.Options).ChildRules(option =>
                option.RuleFor(o => o.OptionText).MaximumLength(1000));
            // Ordering / Labeling grade by comparing item texts, so a blank item is unanswerable.
            question.RuleFor(q => q.Options)
                .Must(o => o.All(x => !string.IsNullOrWhiteSpace(x.OptionText)))
                .When(q => q.QuestionType is QuestionType.Ordering or QuestionType.Labeling)
                .WithMessage(_ => ValidationMessages.L(
                    "Every item needs text.",
                    "كل عنصر يحتاج نصًا."));
            question.RuleFor(q => q.Options)
                .Must(o => o.Count is >= 2 and <= MaxOrderingItems)
                .When(q => q.QuestionType == QuestionType.Ordering)
                .WithMessage(_ => ValidationMessages.L(
                    $"Ordering questions need between 2 and {MaxOrderingItems} items.",
                    $"أسئلة الترتيب تحتاج من 2 إلى {MaxOrderingItems} عنصرًا."));
            // Identical items in a row would make every shuffle a correct answer.
            question.RuleFor(q => q.Options)
                .Must(o => o.Select(x => (x.OptionText ?? "").Trim()).Distinct(StringComparer.Ordinal).Count() > 1)
                .When(q => q.QuestionType == QuestionType.Ordering && q.Options.Count >= 2)
                .WithMessage(_ => ValidationMessages.L(
                    "Ordering items must not all be the same.",
                    "عناصر الترتيب لا يمكن أن تكون كلها متطابقة."));
            question.RuleFor(q => q.Options)
                .Must(o => o.Count(IsPin) is >= 1 and <= MaxPins && o.Count <= MaxPins * 2)
                .When(q => q.QuestionType == QuestionType.Labeling)
                .WithMessage(_ => ValidationMessages.L(
                    $"Labeling questions need between 1 and {MaxPins} pins on the image.",
                    $"أسئلة تحديد النقاط تحتاج من 1 إلى {MaxPins} نقطة على الصورة."));
            question.RuleFor(q => q.Options)
                .Must(o => o.Where(IsPin).All(p => p.PinX is >= 0 and <= 100 && p.PinY is >= 0 and <= 100))
                .When(q => q.QuestionType == QuestionType.Labeling)
                .WithMessage(_ => ValidationMessages.L(
                    "Every pin must sit inside the image.",
                    "يجب أن تقع كل نقطة داخل الصورة."));
        });
    }
}
