using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Assessments;

// --- Student-facing shapes (never expose correct answers) ---

public sealed record TakeOptionDto(Guid Id, string OptionText);
/// <summary>A Labeling pin as the student sees it: a numbered spot on the image — never its name.</summary>
public sealed record TakePinDto(Guid Id, int Number, decimal X, decimal Y);
/// <summary>
/// <paramref name="Options"/>: MCQ choices, or an Ordering question's items already shuffled.
/// Labeling sends <paramref name="Pins"/> plus a shuffled <paramref name="WordBank"/> of names
/// (empty when <paramref name="TypedLabels"/>) — never options, whose ids would pair each name
/// with its pin. <paramref name="AnswerPhotos"/>: the photos this student already attached to
/// their answer in this attempt (they survive a reload, unlike typed text).
/// </summary>
public sealed record TakeQuestionDto(
    Guid Id, QuestionType QuestionType, string QuestionText, decimal Points, int SortOrder,
    IReadOnlyList<TakeOptionDto> Options, IReadOnlyList<QuestionImageDto> Images,
    IReadOnlyList<TakePinDto>? Pins = null, IReadOnlyList<string>? WordBank = null, bool TypedLabels = false,
    IReadOnlyList<AnswerPhotoDto>? AnswerPhotos = null);
public sealed record AttemptDto(
    Guid AttemptId, Guid ExamId, string ExamTitle, int DurationMinutes,
    DateTime StartedAtUtc, DateTime DeadlineUtc, IReadOnlyList<TakeQuestionDto> Questions);

/// <summary>
/// One answer. Text / single-option kinds use the first two fields; the structured kinds use
/// theirs: <paramref name="OrderedOptionIds"/> (Ordering — the items in the student's sequence),
/// <paramref name="PinLabels"/> (Labeling — pin id → the name given) and
/// <paramref name="Sketch"/> (Drawing — the drawing pad's scene JSON).
/// </summary>
public sealed record SubmitAnswerItem(
    Guid QuestionId, string? AnswerText, Guid? SelectedOptionId,
    IReadOnlyList<Guid>? OrderedOptionIds = null,
    IReadOnlyDictionary<Guid, string>? PinLabels = null,
    string? Sketch = null);
public sealed record SubmitAttemptRequest(IReadOnlyList<SubmitAnswerItem> Answers);
public sealed record AttemptResultDto(Guid AttemptId, AttemptStatus Status, decimal? TotalScore, decimal MaxScore, bool PendingManualGrading);

// --- Teacher-facing shapes ---

public sealed record AttemptSummaryDto(
    Guid AttemptId, Guid StudentId, string StudentName, string? StudentNameAr,
    DateTime StartedAtUtc, DateTime? SubmittedAtUtc, AttemptStatus Status, decimal? TotalScore,
    /// <summary>Answers scored by the AI that the teacher has not confirmed or changed yet.</summary>
    int AiGradesAwaitingReview = 0);

public sealed record QuestionStatDto(
    Guid QuestionId, string QuestionText, QuestionType QuestionType, int Answered, int Correct,
    /// <summary>Essay question carrying a model answer, i.e. one the AI can grade.</summary>
    bool HasModelAnswer = false);

public sealed record ExamResultsDto(
    Guid ExamId, string Title, decimal MaxScore,
    int AttemptCount, int SubmittedCount, decimal? AverageScore, decimal? HighestScore,
    IReadOnlyList<AttemptSummaryDto> Attempts, IReadOnlyList<QuestionStatDto> QuestionStats);

/// <summary>
/// One line of an Ordering / Labeling answer read against its key. Ordering: the item that
/// belongs at this position (<paramref name="OptionText"/>) and the one the student put there
/// (<paramref name="Given"/>). Labeling: the pin, its name and the name the student gave it.
/// Marked here so the review screens never re-implement the matching rules.
/// </summary>
public sealed record ReviewOptionDto(
    Guid Id, string OptionText, int SortOrder, decimal? PinX, decimal? PinY,
    string? Given, bool GivenCorrect);

public sealed record AnswerReviewDto(
    Guid QuestionId, QuestionType QuestionType, string QuestionText, decimal Points,
    string? AnswerText, Guid? SelectedOptionId, string? SelectedOptionText,
    bool? IsCorrect, decimal? AwardedPoints, string? TeacherComment, string? CorrectAnswer,
    IReadOnlyList<QuestionImageDto> Images,
    /// <summary>Who produced the score; <see cref="GradeSource.Ai"/> = awaiting the teacher's review.</summary>
    GradeSource? GradedBy = null,
    decimal? AiSuggestedPoints = null,
    string? AiFeedback = null,
    /// <summary>The structured answer as stored (see <see cref="ExamAnswer.AnswerData"/>).</summary>
    string? AnswerData = null,
    /// <summary>Ordering / Labeling: the answer key, each line marked against the student's answer.</summary>
    IReadOnlyList<ReviewOptionDto>? KeyOptions = null,
    /// <summary>Photos the student attached to this answer (handwritten working, a drawing on paper).</summary>
    IReadOnlyList<AnswerPhotoDto>? AnswerPhotos = null,
    /// <summary>The student's own review only: a question they left unanswered, listed with
    /// its key so it can still be learned from. It scored nothing.</summary>
    bool Unanswered = false);

public sealed record AttemptReviewDto(AttemptSummaryDto Summary, IReadOnlyList<AnswerReviewDto> Answers);

public sealed record GradeAnswerRequest(decimal AwardedPoints, string? TeacherComment);

public interface IExamAttemptService
{
    /// <summary>Student: start (or resume) an attempt; questions come without correct answers.</summary>
    Task<AttemptDto> StartAsync(Guid examId, CancellationToken ct = default);
    /// <summary>Student: submit answers; objective questions are auto-graded immediately.</summary>
    Task<AttemptResultDto> SubmitAsync(Guid examId, SubmitAttemptRequest request, CancellationToken ct = default);

    /// <summary>Student: attach a photo to their answer to a written question (short answer,
    /// essay, drawing) while the attempt is still open. A photographed answer is graded by the teacher.</summary>
    Task<AnswerPhotoDto> AddAnswerPhotoAsync(Guid examId, Guid questionId, FileUpload upload, CancellationToken ct = default);
    /// <summary>Student: take back a photo attached during the open attempt.</summary>
    Task RemoveAnswerPhotoAsync(Guid examId, Guid photoId, CancellationToken ct = default);

    Task<ExamResultsDto> GetResultsAsync(Guid examId, CancellationToken ct = default);
    Task<AttemptReviewDto> GetAttemptAsync(Guid attemptId, CancellationToken ct = default);
    /// <summary>Student: review every question of the exam against their own answers, once it
    /// is graded (a lesson quiz: passed) and its availability window has closed — see
    /// <see cref="Exam.ReviewableAttempt"/> and <see cref="Exam.AnswersSealedUntil"/>.</summary>
    Task<AttemptReviewDto> GetMyReviewAsync(Guid examId, CancellationToken ct = default);
    /// <summary>Teacher: score a subjective answer; totals and status recompute.</summary>
    Task<AttemptReviewDto> GradeAnswerAsync(Guid attemptId, Guid questionId, GradeAnswerRequest request, CancellationToken ct = default);
}

public sealed class ExamAttemptService(
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IRepository<ExamAnswer> answers,
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    AnswerPhotoStore answerPhotos,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IStreamTokenService streamTokens,
    ILessonGateService lessonGates,
    ILessonEntitlements entitlements,
    INotificationService notificationService,
    IClock clock,
    IOptions<AppOptions> appOptions) : IExamAttemptService
{
    // Same lifetime as lesson-file grants (App:LessonGrantHours, default 24h, floor 1h).
    private TimeSpan GrantLifetime => TimeSpan.FromHours(Math.Max(1, appOptions.Value.LessonGrantHours));

    public async Task<AttemptDto> StartAsync(Guid examId, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions.OrderBy(q => q.SortOrder)).ThenInclude(q => q.Options.OrderBy(o => o.SortOrder))
            .Include(e => e.Questions.OrderBy(q => q.SortOrder)).ThenInclude(q => q.Images.OrderBy(i => i.SortOrder))
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var student = await RequireEnrolledStudentAsync(exam, ct);

        var now = clock.UtcNow;
        if (exam.Status != AssessmentStatus.Published)
            throw new ForbiddenAccessException(ValidationMessages.L("This exam is not open.", "هذا الامتحان غير متاح."));
        if (exam.AvailableFromUtc is { } from && now < from)
            throw new ForbiddenAccessException(ValidationMessages.L("This exam has not started yet.", "لم يبدأ هذا الامتحان بعد."));
        if (exam.AvailableToUtc is { } to && now >= to)
            throw new ForbiddenAccessException(ValidationMessages.L("This exam is no longer available.", "لم يعد هذا الامتحان متاحًا."));

        // A lesson quiz is part of the lesson's progression: its lesson must be reachable
        // (no earlier gate) and its own videos fully watched before the quiz can start.
        if (exam.LessonId is { } lessonId)
        {
            await lessonGates.EnsureNotLockedAsync(student.Id, lessonId, ct);
            await lessonGates.EnsureLessonVideosWatchedAsync(student.Id, lessonId, ct);
        }

        var myAttempts = await attempts.Query()
            .Where(a => a.ExamId == examId && a.StudentId == student.Id)
            .OrderByDescending(a => a.StartedAtUtc)
            .ToListAsync(ct);
        // Retakes mean several attempts can exist; only the latest can be in progress.
        var latest = myAttempts.FirstOrDefault();
        var attempt = latest is { Status: AttemptStatus.InProgress } ? latest : null;
        if (attempt is not null)
        {
            if (attempt.IsReopened)
            {
                // The teacher extended the exam after this attempt ran out unsubmitted. Its
                // answers never reached the server, so it starts over on a fresh clock — same
                // questions in the same order, photos kept.
                attempt.ResumedAtUtc = now;
                await unitOfWork.SaveChangesAsync(ct);
            }
            else if (attempt.HasTimedOut(exam.DurationMinutes, exam.AvailableToUtc, now))
            {
                throw new ForbiddenAccessException(ValidationMessages.L(
                    "The time for this exam has run out.", "انتهى وقت هذا الامتحان."));
            }
        }
        // A retake the teacher granted while extending the exam skips the rules below.
        else if (latest is { IsReopened: false })
        {
            if (myAttempts.Any(a => a.Status == AttemptStatus.Submitted))
                throw new ConflictException(ValidationMessages.L(
                    "Your previous attempt is still being graded.",
                    "محاولتك السابقة لا تزال قيد التصحيح."));

            // Lesson quizzes gate progression, so a failed (fully graded) attempt may be
            // retaken until the student passes; standalone exams keep the single attempt
            // unless the teacher grants a retake.
            var maxScore = exam.Questions.Sum(q => q.Points);
            var passed = myAttempts.Any(a =>
                a.Status == AttemptStatus.Graded && Exam.IsPassing(exam.PassPercent, a.TotalScore, maxScore));
            if (exam.LessonId is null || passed)
                throw new ConflictException(ValidationMessages.L("You have already submitted this exam.", "لقد سلّمت هذا الامتحان بالفعل."));
        }

        if (attempt is null)
        {
            attempt = new ExamAttempt
            {
                TenantId = exam.TenantId,
                ExamId = exam.Id,
                StudentId = student.Id,
                StartedAtUtc = now
            };
            await attempts.AddAsync(attempt, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }

        var shuffledQuestions = OrderQuestions(exam.Questions, attempt.Id);
        var priorAttempt = myAttempts.FirstOrDefault(a => a.Id != attempt.Id);
        if (priorAttempt is not null && shuffledQuestions.Count > 1)
        {
            var priorOrder = OrderQuestions(exam.Questions, priorAttempt.Id);
            if (shuffledQuestions.Select(q => q.Id).SequenceEqual(priorOrder.Select(q => q.Id)))
                shuffledQuestions = [.. shuffledQuestions.Skip(1), shuffledQuestions[0]];
        }

        // A resumed attempt gets back the photos already attached to it.
        var photos = await answerPhotos.ForAttemptAsync(attempt.Id, ct);
        return new AttemptDto(
            attempt.Id, exam.Id, exam.Title, exam.DurationMinutes,
            attempt.ClockStartedAtUtc,
            attempt.DeadlineUtc(exam.DurationMinutes, exam.AvailableToUtc),
            shuffledQuestions
                .Select(q => ToTakeQuestion(q, attempt.Id) with { AnswerPhotos = photos[q.Id].ToList() })
                .ToList());
    }

    private TakeQuestionDto ToTakeQuestion(ExamQuestion q, Guid attemptId)
    {
        // Sanitized like the rest of the shape: id/caption/tokened url only.
        var images = q.Images.OrderBy(i => i.SortOrder)
            .Select(i => BuildImageDto(i.Id, i.Caption, i.SortOrder)).ToList();
        var inOrder = q.Options.OrderBy(o => o.SortOrder).ToList();

        switch (q.QuestionType)
        {
            case QuestionType.Ordering:
                return new TakeQuestionDto(
                    q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
                    ShuffleItems(inOrder, attemptId).Select(o => new TakeOptionDto(o.Id, o.OptionText)).ToList(),
                    images);

            case QuestionType.Labeling:
                var pins = inOrder.Where(o => o.IsPin)
                    .Select((o, i) => new TakePinDto(o.Id, i + 1, o.PinX!.Value, o.PinY!.Value)).ToList();
                // Pin names and distractors in one pool; a name shared by two pins appears once.
                var wordBank = q.TypedLabels
                    ? []
                    : inOrder.OrderBy(o => ShuffleKey(attemptId, o.Id)).ThenBy(o => o.Id)
                        .Select(o => o.OptionText)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return new TakeQuestionDto(
                    q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
                    [], images, pins, wordBank, q.TypedLabels);

            default:
                return new TakeQuestionDto(
                    q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
                    inOrder.Select(o => new TakeOptionDto(o.Id, o.OptionText)).ToList(), images);
        }
    }

    /// <summary>
    /// An Ordering question's items, shuffled the same way every time this attempt is (re)loaded.
    /// The shuffle must never hand out the answer: if it lands on the correct sequence the items
    /// are rotated by one.
    /// </summary>
    private static List<ExamOption> ShuffleItems(List<ExamOption> inCorrectOrder, Guid attemptId)
    {
        var shuffled = inCorrectOrder.OrderBy(o => ShuffleKey(attemptId, o.Id)).ThenBy(o => o.Id).ToList();
        if (shuffled.Count > 1 &&
            shuffled.Select(o => o.OptionText).SequenceEqual(inCorrectOrder.Select(o => o.OptionText)))
            shuffled = [.. shuffled.Skip(1), shuffled[0]];
        return shuffled;
    }

    public async Task<AttemptResultDto> SubmitAsync(Guid examId, SubmitAttemptRequest request, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var student = await RequireEnrolledStudentAsync(exam, ct);
        var attempt = await RequireOpenAttemptAsync(exam, student, ct);
        var now = clock.UtcNow;

        // A photo is an answer in itself: a question the student only photographed still gets
        // its answer row, so the teacher finds it waiting in the review.
        var photographed = await answerPhotos.QuestionsWithPhotosAsync(attempt.Id, ct);
        var answered = request.Answers.Select(a => a.QuestionId).ToHashSet();
        var items = request.Answers.Concat(photographed
            .Where(questionId => !answered.Contains(questionId))
            .Select(questionId => new SubmitAnswerItem(questionId, null, null)));

        var questionsById = exam.Questions.ToDictionary(q => q.Id);
        var autoTotal = 0m;
        var pendingManual = 0;
        foreach (var item in items)
        {
            if (!questionsById.TryGetValue(item.QuestionId, out var question))
                continue; // ignore answers to unknown questions

            var (isCorrect, points, answerData) = AutoGrade(question, item, photographed.Contains(question.Id));
            if (points is null) pendingManual++;
            else autoTotal += points.Value;

            await answers.AddAsync(new ExamAnswer
            {
                ExamAttemptId = attempt.Id,
                ExamQuestionId = question.Id,
                AnswerText = item.AnswerText,
                SelectedOptionId = item.SelectedOptionId,
                AnswerData = answerData,
                IsCorrect = isCorrect,
                AwardedPoints = points,
                GradedBy = points is null ? null : GradeSource.Auto
            }, ct);
        }

        attempt.SubmittedAtUtc = now;
        attempt.Status = pendingManual > 0 ? AttemptStatus.Submitted : AttemptStatus.Graded;
        attempt.TotalScore = autoTotal;

        await unitOfWork.SaveChangesAsync(ct);

        // A fully auto-graded standalone exam is final right here — tell the parents.
        // Lesson quizzes are retakeable practice gates, so their attempts stay quiet.
        if (attempt.Status == AttemptStatus.Graded && exam.LessonId is null)
            await notificationService.NotifyExamGradedAsync(
                student.Id, exam.Title, attempt.TotalScore ?? 0, exam.Questions.Sum(q => q.Points), isUpdate: false, ct: ct);

        return new AttemptResultDto(
            attempt.Id, attempt.Status, attempt.TotalScore,
            exam.Questions.Sum(q => q.Points), pendingManual > 0);
    }

    public async Task<AnswerPhotoDto> AddAnswerPhotoAsync(
        Guid examId, Guid questionId, FileUpload upload, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);
        var student = await RequireEnrolledStudentAsync(exam, ct);
        var attempt = await RequireOpenAttemptAsync(exam, student, ct);

        var question = exam.Questions.FirstOrDefault(q => q.Id == questionId)
            ?? throw new NotFoundException(nameof(ExamQuestion), questionId);
        if (!AcceptsPhotos(question.QuestionType))
            throw new ConflictException(ValidationMessages.L(
                "This question cannot be answered with a photo.",
                "لا يمكن الإجابة عن هذا السؤال بصورة."));

        return await answerPhotos.AddAsync(
            exam.TenantId, student.Id, AnswerPhotoOwner.ExamAnswer(attempt.Id, question.Id),
            upload, AnswerPhotoStore.MaxPerExamAnswer, ct);
    }

    public async Task RemoveAnswerPhotoAsync(Guid examId, Guid photoId, CancellationToken ct = default)
    {
        var exam = await exams.GetByIdAsync(examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);
        var student = await RequireEnrolledStudentAsync(exam, ct);
        var attempt = await RequireOpenAttemptAsync(exam, student, ct);

        // Scoped to this open attempt: a submitted answer's photos can no longer be taken back.
        var photo = await answerPhotos.FindInAttemptAsync(photoId, attempt.Id, student.Id, ct)
            ?? throw new NotFoundException(nameof(AnswerPhoto), photoId);
        await answerPhotos.RemoveAsync(photo, ct);
    }

    /// <summary>The written kinds, where working on paper is a natural answer. The objective
    /// kinds are marked by the machine and have nothing a photo could add.</summary>
    private static bool AcceptsPhotos(QuestionType type) =>
        type is QuestionType.ShortAnswer or QuestionType.Essay or QuestionType.Drawing;

    /// <summary>The student's attempt, still in progress and inside its time — the one state in
    /// which answers (and their photos) may change.</summary>
    private async Task<ExamAttempt> RequireOpenAttemptAsync(Exam exam, Student student, CancellationToken ct)
    {
        // Retakes mean several attempts can exist; only the latest can be in progress.
        var attempt = await attempts.Query()
            .Include(a => a.Answers)
            .Where(a => a.ExamId == exam.Id && a.StudentId == student.Id)
            .OrderByDescending(a => a.StartedAtUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Attempt", exam.Id);
        if (attempt.Status != AttemptStatus.InProgress)
            throw new ConflictException(ValidationMessages.L("This attempt was already submitted.", "تم تسليم هذه المحاولة بالفعل."));

        // A reopened attempt only runs again once the student opens it (StartAsync restarts its clock).
        if (attempt.IsReopened || attempt.HasTimedOut(exam.DurationMinutes, exam.AvailableToUtc, clock.UtcNow))
            throw new ForbiddenAccessException(ValidationMessages.L("The time for this exam has run out.", "انتهى وقت هذا الامتحان."));

        return attempt;
    }

    public async Task<ExamResultsDto> GetResultsAsync(Guid examId, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var attemptList = await attempts.Query()
            .Where(a => a.ExamId == examId)
            .OrderBy(a => a.Student!.FirstName)
            .Select(a => new AttemptSummaryDto(
                a.Id, a.StudentId, a.Student!.FirstName + " " + a.Student.LastName,
                a.Student.FirstNameAr + " " + a.Student.LastNameAr,
                a.StartedAtUtc, a.SubmittedAtUtc, a.Status, a.TotalScore,
                a.Answers.Count(x => x.GradedBy == GradeSource.Ai)))
            .ToListAsync(ct);

        var stats = await answers.Query()
            .Where(a => a.Question!.ExamId == examId)
            .GroupBy(a => a.ExamQuestionId)
            .Select(g => new { QuestionId = g.Key, Answered = g.Count(), Correct = g.Count(a => a.IsCorrect == true) })
            .ToDictionaryAsync(x => x.QuestionId, ct);

        var submitted = attemptList.Where(a => a.Status != AttemptStatus.InProgress).ToList();
        return new ExamResultsDto(
            exam.Id, exam.Title, exam.Questions.Sum(q => q.Points),
            attemptList.Count, submitted.Count,
            submitted.Count > 0 ? Math.Round(submitted.Average(a => a.TotalScore ?? 0), 2) : null,
            submitted.Count > 0 ? submitted.Max(a => a.TotalScore ?? 0) : null,
            attemptList,
            exam.Questions.OrderBy(q => q.SortOrder).Select(q => new QuestionStatDto(
                q.Id, q.QuestionText, q.QuestionType,
                stats.TryGetValue(q.Id, out var s) ? s.Answered : 0,
                stats.TryGetValue(q.Id, out var s2) ? s2.Correct : 0,
                q.HasModelAnswer)).ToList());
    }

    public async Task<AttemptReviewDto> GetAttemptAsync(Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await attempts.Query()
            .Include(a => a.Student)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Options)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Images)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw new NotFoundException("Attempt", attemptId);

        return ToReview(attempt, await answerPhotos.ForAttemptAsync(attempt.Id, ct));
    }

    public async Task<AttemptReviewDto> GetMyReviewAsync(Guid examId, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .Include(e => e.Questions).ThenInclude(q => q.Images)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var student = await RequireEnrolledStudentAsync(exam, ct);

        var myAttempts = await attempts.Query()
            .Where(a => a.ExamId == examId && a.StudentId == student.Id)
            .ToListAsync(ct);
        var reviewable = Exam.ReviewableAttempt(
                exam.LessonId, exam.PassPercent, exam.Questions.Sum(q => q.Points), myAttempts)
            ?? throw new ForbiddenAccessException(exam.LessonId is null
                ? ValidationMessages.L(
                    "Answer review unlocks once this exam is graded.",
                    "تتاح مراجعة الإجابات بعد تصحيح هذا الامتحان.")
                : ValidationMessages.L(
                    "Answer review unlocks after you pass this quiz.",
                    "تتاح مراجعة الإجابات بعد اجتياز هذا الاختبار."));

        // Graded, but classmates can still sit the exam: the answers wait for it to close.
        if (Exam.AnswersSealedUntil(exam.AvailableToUtc, clock.UtcNow) is not null)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Answer review opens once this exam closes.",
                "تتاح مراجعة الإجابات بعد انتهاء موعد هذا الامتحان."));

        // The AI's notes are addressed to the teacher and stay on the teacher's side. The
        // essay's model answer does reach the student: the attempt is final by now, and it
        // shows what a full-mark answer looks like whatever they scored.
        var review = await GetAttemptAsync(reviewable.Id, ct);
        var answered = review.Answers.ToDictionary(a => a.QuestionId);
        return review with
        {
            // Every question of the exam, in its order: one the student skipped has no answer
            // row, and is listed with its key all the same.
            Answers = exam.Questions.OrderBy(q => q.SortOrder)
                .Select(q => answered.TryGetValue(q.Id, out var answer)
                    ? answer with { GradedBy = null, AiSuggestedPoints = null, AiFeedback = null }
                    : ToUnansweredReview(q))
                .ToList()
        };
    }

    public async Task<AttemptReviewDto> GradeAnswerAsync(
        Guid attemptId, Guid questionId, GradeAnswerRequest request, CancellationToken ct = default)
    {
        var attempt = await attempts.Query()
            .Include(a => a.Student)
            .Include(a => a.Exam!).ThenInclude(e => e.Questions)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Options)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Images)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw new NotFoundException("Attempt", attemptId);

        var answer = attempt.Answers.FirstOrDefault(a => a.ExamQuestionId == questionId)
            ?? throw new NotFoundException("Answer", questionId);
        var maxPoints = answer.Question!.Points;
        if (request.AwardedPoints < 0 || request.AwardedPoints > maxPoints)
            throw new ConflictException(ValidationMessages.L($"Points must be between 0 and {maxPoints}.", $"يجب أن تكون الدرجة بين 0 و{maxPoints}."));

        answer.AwardedPoints = request.AwardedPoints;
        answer.IsCorrect = request.AwardedPoints >= maxPoints;
        answer.TeacherComment = request.TeacherComment;
        // Saving — even the same score the AI proposed — is the teacher's review: the answer
        // leaves the "awaiting review" state and no later AI pass may overwrite it.
        answer.GradedBy = GradeSource.Teacher;

        var change = attempt.RecomputeScore();

        await unitOfWork.SaveChangesAsync(ct);

        // Scoring the last pending answer finalizes the attempt — tell the parents. Changing a
        // score on an already-final attempt tells them again, worded as an update, so a corrected
        // grade never sits silently behind the one they were first sent. Re-saving the same score
        // (editing only the comment, or confirming the AI's score) stays quiet. Lesson quizzes
        // never notify (see SubmitAsync).
        if (change != GradeChange.None && attempt.Exam!.LessonId is null)
            await notificationService.NotifyExamGradedAsync(
                attempt.StudentId, attempt.Exam.Title, attempt.TotalScore ?? 0,
                attempt.Exam.Questions.Sum(q => q.Points), isUpdate: change == GradeChange.Revised, ct: ct);

        return ToReview(attempt, await answerPhotos.ForAttemptAsync(attempt.Id, ct));
    }

    /// <summary>Scores one answer. Null points = awaits manual grading. <c>Data</c> is the
    /// canonical JSON of a structured answer (see <see cref="ExamAnswer.AnswerData"/>).
    /// <paramref name="hasPhotos"/>: the student attached photos — nothing here can read those,
    /// so an answer the machine would otherwise mark wrong waits for the teacher instead.</summary>
    private static (bool? IsCorrect, decimal? Points, string? Data) AutoGrade(
        ExamQuestion question, SubmitAnswerItem answer, bool hasPhotos)
    {
        switch (question.QuestionType)
        {
            case QuestionType.Mcq:
                var correctOption = question.Options.FirstOrDefault(o => o.IsCorrect);
                var correct = correctOption is not null && answer.SelectedOptionId == correctOption.Id;
                return (correct, correct ? question.Points : 0, null);

            case QuestionType.TrueFalse:
                var expected = question.CorrectAnswer?.Trim().ToLowerInvariant();
                var given = answer.AnswerText?.Trim().ToLowerInvariant();
                var tfCorrect = expected is not null && given == expected;
                return (tfCorrect, tfCorrect ? question.Points : 0, null);

            case QuestionType.ShortAnswer when !string.IsNullOrWhiteSpace(question.CorrectAnswer):
                var match = AnswerMatcher.Matches(question.CorrectAnswer, answer.AnswerText);
                if (!match && hasPhotos) return (null, null, null);
                return (match, match ? question.Points : 0, null);

            case QuestionType.Ordering:
                var ordering = StructuredAnswers.GradeOrdering(question, answer.OrderedOptionIds);
                return (ordering.IsCorrect, ordering.Points, ordering.Data);

            case QuestionType.Labeling:
                var labeling = StructuredAnswers.GradeLabeling(question, answer.PinLabels);
                return (labeling.IsCorrect, labeling.Points, labeling.Data);

            case QuestionType.Drawing:
                // A real sketch waits for the teacher — and so does a drawing made on paper and
                // photographed; with neither there is nothing to grade.
                if (StructuredAnswers.IsValidSketch(answer.Sketch)) return (null, null, answer.Sketch);
                return hasPhotos ? (null, null, null) : (false, 0, null);

            default:
                // Essay (and short answers without an expected value) await manual grading.
                return (null, null, null);
        }
    }

    private static ulong ShuffleKey(Guid attemptId, Guid questionId)
    {
        Span<byte> input = stackalloc byte[32];
        attemptId.TryWriteBytes(input[..16]);
        questionId.TryWriteBytes(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return BitConverter.ToUInt64(hash);
    }

    private static List<ExamQuestion> OrderQuestions(IEnumerable<ExamQuestion> questions, Guid attemptId) =>
        questions.OrderBy(q => ShuffleKey(attemptId, q.Id)).ThenBy(q => q.Id).ToList();

    private async Task<Student> RequireEnrolledStudentAsync(Exam exam, CancellationToken ct)
    {
        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        // A lesson quiz goes with its lesson: whoever enrolled in the lesson on their own takes
        // it, and a purchase-only lesson's quiz is theirs alone.
        if (exam.LessonId is { } lessonId)
        {
            if (await entitlements.OwnsAsync(student.Id, lessonId, ct)) return student;
            if (await entitlements.IsPurchaseOnlyAsync(lessonId, ct))
                throw new ForbiddenAccessException(LessonEntitlements.PurchaseRequiredMessage());
        }

        var enrolled = await enrollments.Query().AnyAsync(e =>
            e.StudentId == student.Id &&
            e.Status == GroupStudentStatus.Active &&
            (exam.GroupId == null ? e.Group!.CourseId == exam.CourseId : e.GroupId == exam.GroupId), ct);
        if (!enrolled)
            throw new ForbiddenAccessException(ValidationMessages.L("You are not enrolled in this exam's group.", "أنت غير مسجّل في مجموعة هذا الامتحان."));

        return student;
    }

    private AttemptReviewDto ToReview(ExamAttempt attempt, ILookup<Guid, AnswerPhotoDto> photos) => new(
        new AttemptSummaryDto(
            attempt.Id, attempt.StudentId, attempt.Student!.FullName, attempt.Student.FullNameAr,
            attempt.StartedAtUtc, attempt.SubmittedAtUtc, attempt.Status, attempt.TotalScore,
            attempt.Answers.Count(a => a.AwaitsTeacherReview)),
        attempt.Answers
            .OrderBy(a => a.Question!.SortOrder)
            .Select(a => new AnswerReviewDto(
                a.ExamQuestionId, a.Question!.QuestionType, a.Question.QuestionText, a.Question.Points,
                a.AnswerText, a.SelectedOptionId,
                a.Question.Options.FirstOrDefault(o => o.Id == a.SelectedOptionId)?.OptionText,
                a.IsCorrect, a.AwardedPoints, a.TeacherComment, CorrectAnswerText(a.Question),
                a.Question.Images.OrderBy(i => i.SortOrder)
                    .Select(i => BuildImageDto(i.Id, i.Caption, i.SortOrder)).ToList(),
                a.GradedBy, a.AiSuggestedPoints, a.AiFeedback,
                a.AnswerData, StructuredAnswers.ReviewRows(a.Question, a.AnswerData),
                photos[a.ExamQuestionId].ToList()))
            .ToList());

    /// <summary>A question the student left unanswered, read against its key: nothing given,
    /// nothing scored.</summary>
    private AnswerReviewDto ToUnansweredReview(ExamQuestion question) => new(
        question.Id, question.QuestionType, question.QuestionText, question.Points,
        AnswerText: null, SelectedOptionId: null, SelectedOptionText: null,
        IsCorrect: false, AwardedPoints: 0, TeacherComment: null, CorrectAnswerText(question),
        question.Images.OrderBy(i => i.SortOrder)
            .Select(i => BuildImageDto(i.Id, i.Caption, i.SortOrder)).ToList(),
        KeyOptions: StructuredAnswers.ReviewRows(question, null),
        Unanswered: true);

    /// <summary>Builds the client-facing image DTO with a short-lived tokened stream URL for the
    /// CURRENT user — the storage path itself never appears in any DTO.</summary>
    private QuestionImageDto BuildImageDto(Guid imageId, string? caption, int sortOrder)
    {
        var token = streamTokens.Issue(imageId, currentUser.UserId ?? Guid.Empty, GrantLifetime);
        return new QuestionImageDto(
            imageId, caption, sortOrder,
            $"/api/v1/exams/question-images/{imageId}/stream?token={Uri.EscapeDataString(token)}");
    }

    private static string? CorrectAnswerText(ExamQuestion question) =>
        question.QuestionType == QuestionType.Mcq
            ? question.Options.FirstOrDefault(o => o.IsCorrect)?.OptionText
            : question.CorrectAnswer;
}
