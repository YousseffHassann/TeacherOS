using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Assessments;

// --- Student-facing shapes (never expose correct answers) ---

public sealed record TakeOptionDto(Guid Id, string OptionText);
public sealed record TakeQuestionDto(Guid Id, QuestionType QuestionType, string QuestionText, decimal Points, int SortOrder, IReadOnlyList<TakeOptionDto> Options);
public sealed record AttemptDto(
    Guid AttemptId, Guid ExamId, string ExamTitle, int DurationMinutes,
    DateTime StartedAtUtc, DateTime DeadlineUtc, IReadOnlyList<TakeQuestionDto> Questions);

public sealed record SubmitAnswerItem(Guid QuestionId, string? AnswerText, Guid? SelectedOptionId);
public sealed record SubmitAttemptRequest(IReadOnlyList<SubmitAnswerItem> Answers);
public sealed record AttemptResultDto(Guid AttemptId, AttemptStatus Status, decimal? TotalScore, decimal MaxScore, bool PendingManualGrading);

// --- Teacher-facing shapes ---

public sealed record AttemptSummaryDto(
    Guid AttemptId, Guid StudentId, string StudentName, string? StudentNameAr,
    DateTime StartedAtUtc, DateTime? SubmittedAtUtc, AttemptStatus Status, decimal? TotalScore);

public sealed record QuestionStatDto(Guid QuestionId, string QuestionText, QuestionType QuestionType, int Answered, int Correct);

public sealed record ExamResultsDto(
    Guid ExamId, string Title, decimal MaxScore,
    int AttemptCount, int SubmittedCount, decimal? AverageScore, decimal? HighestScore,
    IReadOnlyList<AttemptSummaryDto> Attempts, IReadOnlyList<QuestionStatDto> QuestionStats);

public sealed record AnswerReviewDto(
    Guid QuestionId, QuestionType QuestionType, string QuestionText, decimal Points,
    string? AnswerText, Guid? SelectedOptionId, string? SelectedOptionText,
    bool? IsCorrect, decimal? AwardedPoints, string? TeacherComment, string? CorrectAnswer);

public sealed record AttemptReviewDto(AttemptSummaryDto Summary, IReadOnlyList<AnswerReviewDto> Answers);

public sealed record GradeAnswerRequest(decimal AwardedPoints, string? TeacherComment);

public interface IExamAttemptService
{
    /// <summary>Student: start (or resume) an attempt; questions come without correct answers.</summary>
    Task<AttemptDto> StartAsync(Guid examId, CancellationToken ct = default);
    /// <summary>Student: submit answers; objective questions are auto-graded immediately.</summary>
    Task<AttemptResultDto> SubmitAsync(Guid examId, SubmitAttemptRequest request, CancellationToken ct = default);

    Task<ExamResultsDto> GetResultsAsync(Guid examId, CancellationToken ct = default);
    Task<AttemptReviewDto> GetAttemptAsync(Guid attemptId, CancellationToken ct = default);
    /// <summary>Teacher: score a subjective answer; totals and status recompute.</summary>
    Task<AttemptReviewDto> GradeAnswerAsync(Guid attemptId, Guid questionId, GradeAnswerRequest request, CancellationToken ct = default);
}

public sealed class ExamAttemptService(
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IRepository<ExamAnswer> answers,
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock) : IExamAttemptService
{
    public async Task<AttemptDto> StartAsync(Guid examId, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions.OrderBy(q => q.SortOrder)).ThenInclude(q => q.Options.OrderBy(o => o.SortOrder))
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

        var myAttempts = await attempts.Query()
            .Where(a => a.ExamId == examId && a.StudentId == student.Id)
            .OrderByDescending(a => a.StartedAtUtc)
            .ToListAsync(ct);
        var attempt = myAttempts.FirstOrDefault(a => a.Status == AttemptStatus.InProgress);
        if (attempt is null && myAttempts.Count > 0)
        {
            if (myAttempts.Any(a => a.Status == AttemptStatus.Submitted))
                throw new ConflictException(ValidationMessages.L(
                    "Your previous attempt is still being graded.",
                    "محاولتك السابقة لا تزال قيد التصحيح."));

            // Lesson quizzes gate progression, so a failed (fully graded) attempt may be
            // retaken until the student passes; standalone exams keep the single attempt.
            var maxScore = exam.Questions.Sum(q => q.Points);
            var passed = maxScore > 0 && myAttempts
                .Where(a => a.Status == AttemptStatus.Graded)
                .Any(a => (a.TotalScore ?? 0) * 100 >= exam.PassPercent * maxScore);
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

        return new AttemptDto(
            attempt.Id, exam.Id, exam.Title, exam.DurationMinutes,
            attempt.StartedAtUtc,
            Deadline(exam, attempt),
            exam.Questions.Select(q => new TakeQuestionDto(
                q.Id, q.QuestionType, q.QuestionText, q.Points, q.SortOrder,
                q.Options.Select(o => new TakeOptionDto(o.Id, o.OptionText)).ToList())).ToList());
    }

    public async Task<AttemptResultDto> SubmitAsync(Guid examId, SubmitAttemptRequest request, CancellationToken ct = default)
    {
        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var student = await RequireEnrolledStudentAsync(exam, ct);

        // Retakes mean several attempts can exist; only the latest can be in progress.
        var attempt = await attempts.Query()
            .Include(a => a.Answers)
            .Where(a => a.ExamId == examId && a.StudentId == student.Id)
            .OrderByDescending(a => a.StartedAtUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Attempt", examId);
        if (attempt.Status != AttemptStatus.InProgress)
            throw new ConflictException(ValidationMessages.L("This attempt was already submitted.", "تم تسليم هذه المحاولة بالفعل."));

        var now = clock.UtcNow;
        // Small grace window over the duration so a slow network doesn't void an honest submit.
        if (now > Deadline(exam, attempt).AddMinutes(2))
            throw new ForbiddenAccessException(ValidationMessages.L("The time for this exam has run out.", "انتهى وقت هذا الامتحان."));

        var questionsById = exam.Questions.ToDictionary(q => q.Id);
        var autoTotal = 0m;
        var pendingManual = 0;
        foreach (var item in request.Answers)
        {
            if (!questionsById.TryGetValue(item.QuestionId, out var question))
                continue; // ignore answers to unknown questions

            var (isCorrect, points) = AutoGrade(question, item);
            if (points is null) pendingManual++;
            else autoTotal += points.Value;

            await answers.AddAsync(new ExamAnswer
            {
                ExamAttemptId = attempt.Id,
                ExamQuestionId = question.Id,
                AnswerText = item.AnswerText,
                SelectedOptionId = item.SelectedOptionId,
                IsCorrect = isCorrect,
                AwardedPoints = points
            }, ct);
        }

        attempt.SubmittedAtUtc = now;
        attempt.Status = pendingManual > 0 ? AttemptStatus.Submitted : AttemptStatus.Graded;
        attempt.TotalScore = autoTotal;

        await unitOfWork.SaveChangesAsync(ct);

        return new AttemptResultDto(
            attempt.Id, attempt.Status, attempt.TotalScore,
            exam.Questions.Sum(q => q.Points), pendingManual > 0);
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
                a.StartedAtUtc, a.SubmittedAtUtc, a.Status, a.TotalScore))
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
                stats.TryGetValue(q.Id, out var s2) ? s2.Correct : 0)).ToList());
    }

    public async Task<AttemptReviewDto> GetAttemptAsync(Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await attempts.Query()
            .Include(a => a.Student)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw new NotFoundException("Attempt", attemptId);

        return ToReview(attempt);
    }

    public async Task<AttemptReviewDto> GradeAnswerAsync(
        Guid attemptId, Guid questionId, GradeAnswerRequest request, CancellationToken ct = default)
    {
        var attempt = await attempts.Query()
            .Include(a => a.Student)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question!).ThenInclude(q => q.Options)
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

        attempt.TotalScore = attempt.Answers.Sum(a => a.AwardedPoints ?? 0);
        attempt.Status = attempt.Answers.All(a => a.AwardedPoints is not null)
            ? AttemptStatus.Graded
            : AttemptStatus.Submitted;

        await unitOfWork.SaveChangesAsync(ct);
        return ToReview(attempt);
    }

    private static (bool? IsCorrect, decimal? Points) AutoGrade(ExamQuestion question, SubmitAnswerItem answer)
    {
        switch (question.QuestionType)
        {
            case QuestionType.Mcq:
                var correctOption = question.Options.FirstOrDefault(o => o.IsCorrect);
                var correct = correctOption is not null && answer.SelectedOptionId == correctOption.Id;
                return (correct, correct ? question.Points : 0);

            case QuestionType.TrueFalse:
                var expected = question.CorrectAnswer?.Trim().ToLowerInvariant();
                var given = answer.AnswerText?.Trim().ToLowerInvariant();
                var tfCorrect = expected is not null && given == expected;
                return (tfCorrect, tfCorrect ? question.Points : 0);

            case QuestionType.ShortAnswer when !string.IsNullOrWhiteSpace(question.CorrectAnswer):
                var match = string.Equals(
                    question.CorrectAnswer.Trim(), answer.AnswerText?.Trim(),
                    StringComparison.OrdinalIgnoreCase);
                return (match, match ? question.Points : 0);

            default:
                // Essay (and short answers without an expected value) await manual grading.
                return (null, null);
        }
    }

    private static DateTime Deadline(Exam exam, ExamAttempt attempt)
    {
        var byDuration = attempt.StartedAtUtc.AddMinutes(exam.DurationMinutes);
        return exam.AvailableToUtc is { } to && to < byDuration ? to : byDuration;
    }

    private async Task<Student> RequireEnrolledStudentAsync(Exam exam, CancellationToken ct)
    {
        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        var enrolled = await enrollments.Query().AnyAsync(e =>
            e.StudentId == student.Id &&
            e.Status == GroupStudentStatus.Active &&
            (exam.GroupId == null ? e.Group!.CourseId == exam.CourseId : e.GroupId == exam.GroupId), ct);
        if (!enrolled)
            throw new ForbiddenAccessException(ValidationMessages.L("You are not enrolled in this exam's group.", "أنت غير مسجّل في مجموعة هذا الامتحان."));

        return student;
    }

    private static AttemptReviewDto ToReview(ExamAttempt attempt) => new(
        new AttemptSummaryDto(
            attempt.Id, attempt.StudentId, attempt.Student!.FullName, attempt.Student.FullNameAr,
            attempt.StartedAtUtc, attempt.SubmittedAtUtc, attempt.Status, attempt.TotalScore),
        attempt.Answers
            .OrderBy(a => a.Question!.SortOrder)
            .Select(a => new AnswerReviewDto(
                a.ExamQuestionId, a.Question!.QuestionType, a.Question.QuestionText, a.Question.Points,
                a.AnswerText, a.SelectedOptionId,
                a.Question.Options.FirstOrDefault(o => o.Id == a.SelectedOptionId)?.OptionText,
                a.IsCorrect, a.AwardedPoints, a.TeacherComment, a.Question.CorrectAnswer))
            .ToList());
}
