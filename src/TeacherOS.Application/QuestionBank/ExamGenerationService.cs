using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

/// <summary>Builds an exam from the question bank. Difficulty counts, when any are given, drive
/// selection per difficulty; otherwise <see cref="TotalQuestions"/> are chosen at random.</summary>
public sealed record GenerateExamRequest(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    int DurationMinutes,
    Guid SubjectId,
    IReadOnlyList<Guid>? TopicIds,
    int? TotalQuestions,
    int? EasyCount,
    int? MediumCount,
    int? HardCount);

public interface IExamGenerationService
{
    /// <summary>Selects approved bank questions matching the request and creates a Draft exam.</summary>
    Task<ExamDto> GenerateAsync(GenerateExamRequest request, CancellationToken ct = default);
}

public sealed class ExamGenerationService(
    IRepository<Question> bankQuestions,
    IExamService examService,
    IValidator<GenerateExamRequest> validator) : IExamGenerationService
{
    public async Task<ExamDto> GenerateAsync(GenerateExamRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);

        var pool = bankQuestions.Query()
            .Where(q => q.SubjectId == request.SubjectId && q.ReviewStatus == QuestionReviewStatus.Approved);
        if (request.TopicIds is { Count: > 0 } topicIds)
            pool = pool.Where(q => q.TopicId != null && topicIds.Contains(q.TopicId.Value));

        var candidates = await pool.Select(q => new { q.Id, q.Difficulty }).ToListAsync(ct);

        var easy = Math.Max(0, request.EasyCount ?? 0);
        var medium = Math.Max(0, request.MediumCount ?? 0);
        var hard = Math.Max(0, request.HardCount ?? 0);

        List<Guid> selectedIds = (easy + medium + hard) > 0
            ? [
                .. PickRandom(candidates.Where(c => c.Difficulty == QuestionDifficulty.Easy).Select(c => c.Id), easy),
                .. PickRandom(candidates.Where(c => c.Difficulty == QuestionDifficulty.Medium).Select(c => c.Id), medium),
                .. PickRandom(candidates.Where(c => c.Difficulty == QuestionDifficulty.Hard).Select(c => c.Id), hard),
              ]
            : PickRandom(candidates.Select(c => c.Id), request.TotalQuestions ?? 0);

        if (selectedIds.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "No approved questions match these criteria. Approve some questions first.",
                "لا توجد أسئلة معتمدة تطابق هذه المعايير. اعتمد بعض الأسئلة أولًا."));

        var selected = await bankQuestions.Query()
            .Include(q => q.Choices)
            .Include(q => q.Images)
            .Where(q => selectedIds.Contains(q.Id))
            .ToListAsync(ct);

        var payloads = selected
            .OrderBy(_ => Random.Shared.Next()) // shuffle the exam order
            // The bank topic carries over, so the exam feeds the mastery map from day one.
            .Select(q => ToPayload(q) with { TopicId = q.TopicId })
            .ToList();

        var examPayload = new ExamPayload(
            request.CourseId, request.GroupId, request.Title, null,
            request.DurationMinutes, null, null, AssessmentStatus.Draft, payloads);
        return await examService.CreateAsync(examPayload, ct);
    }

    private static List<Guid> PickRandom(IEnumerable<Guid> source, int count) =>
        count <= 0 ? [] : source.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();

    /// <summary>Maps a bank question to an exam question payload. The exam engine requires
    /// single-answer MCQs and has no matching/programming kinds, so those — and ordering
    /// questions whose item sequence can't be trusted — degrade to manually-graded Essay (with
    /// the options folded into the text).</summary>
    private static ExamQuestionPayload ToPayload(Question q)
    {
        var points = q.Marks <= 0 ? 1m : Math.Min(q.Marks, 1000m);
        var choices = q.Choices.OrderBy(c => c.DisplayOrder).ToList();
        // Bank image ids; ExamService resolves them into per-exam snapshot rows. Take only what
        // its per-question cap accepts — an over-cap bank question (pre-cap data) must degrade,
        // not abort the whole generation on ExamService's ConflictException.
        var imageIds = q.Images.OrderBy(i => i.DisplayOrder).Select(i => i.Id).Take(4).ToList();

        switch (q.QuestionType)
        {
            case BankQuestionType.Mcq when choices.Count >= 2 && choices.Count(c => c.IsCorrect) == 1:
                return new ExamQuestionPayload(QuestionType.Mcq, Clamp(q.QuestionText), points, null, q.Explanation,
                    choices.Select(c => new ExamOptionPayload(c.ChoiceText, c.IsCorrect)).ToList(), imageIds);

            case BankQuestionType.TrueFalse when q.CorrectAnswer?.Trim().ToLowerInvariant() is "true" or "false":
                return new ExamQuestionPayload(QuestionType.TrueFalse, Clamp(q.QuestionText), points,
                    q.CorrectAnswer!.Trim().ToLowerInvariant(), q.Explanation, [], imageIds);

            // Only a hand-written ordering question is known to list its items in the correct
            // sequence (the bank form numbers them); an extracted one usually keeps the scrambled
            // list as printed, which must not become an answer key.
            case BankQuestionType.Ordering when q.Source == QuestionSource.Manual
                && choices.Count is >= 2 and <= 12
                && choices.Select(c => c.ChoiceText.Trim()).Distinct(StringComparer.Ordinal).Count() > 1:
                return new ExamQuestionPayload(QuestionType.Ordering, Clamp(q.QuestionText), points, null, q.Explanation,
                    choices.Select(c => new ExamOptionPayload(ClampOption(c.ChoiceText), false)).ToList(), imageIds);

            case BankQuestionType.FillBlank or BankQuestionType.ShortAnswer or BankQuestionType.Mathematical:
                return new ExamQuestionPayload(QuestionType.ShortAnswer, Clamp(q.QuestionText), points,
                    q.CorrectAnswer, q.Explanation, [], imageIds);

            default:
                // Essay, and anything that can't be a single-answer MCQ or clean true/false —
                // keep the choices visible by appending them to the prompt (figures come along too).
                var text = choices.Count == 0
                    ? q.QuestionText
                    : q.QuestionText + "\n\n" + string.Join("\n",
                        choices.Select((c, i) => $"{i + 1}. {c.ChoiceText}"));
                return new ExamQuestionPayload(QuestionType.Essay, Clamp(text), points, null, q.Explanation, [], imageIds);
        }
    }

    private static string Clamp(string text) => text.Length <= 4000 ? text : text[..4000];

    // Bank choices allow 2000 characters; exam options hold 1000.
    private static string ClampOption(string text) => text.Length <= 1000 ? text : text[..1000];
}

public sealed class GenerateExamRequestValidator : AbstractValidator<GenerateExamRequest>
{
    public GenerateExamRequestValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(1, 600);
        RuleFor(x => x)
            .Must(x => (x.TotalQuestions ?? 0) > 0
                       || (x.EasyCount ?? 0) + (x.MediumCount ?? 0) + (x.HardCount ?? 0) > 0)
            .WithMessage(_ => ValidationMessages.L(
                "Request at least one question (a total, or a difficulty breakdown).",
                "اطلب سؤالًا واحدًا على الأقل (إجمالي أو توزيع حسب المستوى)."));
    }
}
