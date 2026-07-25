using FluentValidation;
using TeacherOS.Application.Common;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

/// <summary>
/// Structural rules for a teacher-authored question — the same checks the extraction path runs
/// through <see cref="QuestionValidationService"/>, expressed as FluentValidation so the manual
/// endpoint returns a 400 with per-field messages. Column limits match the clamps in
/// <see cref="QuestionBankService"/>.
/// </summary>
public sealed class CreateQuestionRequestValidator : AbstractValidator<CreateQuestionRequest>
{
    public CreateQuestionRequestValidator()
    {
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.QuestionText).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Marks).GreaterThan(0).LessThanOrEqualTo(1000);
        RuleFor(x => x.Explanation).MaximumLength(4000);
        RuleFor(x => x.CorrectAnswer).MaximumLength(2000);
        RuleFor(x => x.TopicName).MaximumLength(200);
        RuleFor(x => x.EstimatedTimeSeconds).GreaterThan(0)
            .When(x => x.EstimatedTimeSeconds is not null);
        RuleForEach(x => x.Tags).MaximumLength(100).When(x => x.Tags is not null);
        RuleForEach(x => x.Choices).ChildRules(choice =>
                choice.RuleFor(c => c.Text).NotEmpty().MaximumLength(2000))
            .When(x => x.Choices is not null);

        // Multiple choice: at least two options and at least one marked correct.
        RuleFor(x => x.Choices)
            .Must(c => c is { Count: >= 2 })
            .When(x => x.QuestionType == BankQuestionType.Mcq)
            .WithMessage(_ => ValidationMessages.L(
                "A multiple-choice question needs at least two options.",
                "سؤال الاختيار من متعدد يحتاج خيارين على الأقل."));
        RuleFor(x => x.Choices)
            .Must(c => c is not null && c.Any(o => o.IsCorrect))
            .When(x => x.QuestionType == BankQuestionType.Mcq)
            .WithMessage(_ => ValidationMessages.L(
                "Mark at least one option as correct.",
                "حدّد إجابة صحيحة واحدة على الأقل."));

        // Matching / ordering: at least two items to relate or sequence.
        RuleFor(x => x.Choices)
            .Must(c => c is { Count: >= 2 })
            .When(x => x.QuestionType is BankQuestionType.Matching or BankQuestionType.Ordering)
            .WithMessage(_ => ValidationMessages.L(
                "This question type needs at least two items.",
                "هذا النوع من الأسئلة يحتاج عنصرين على الأقل."));

        // True/False: the answer is stored on the question, not in choices.
        RuleFor(x => x.CorrectAnswer)
            .Must(a => a != null && a.Trim().ToLowerInvariant() is "true" or "false")
            .When(x => x.QuestionType == BankQuestionType.TrueFalse)
            .WithMessage(_ => ValidationMessages.L(
                "A true/false question must have a correct answer of 'true' or 'false'.",
                "سؤال الصح والخطأ يحتاج تحديد الإجابة: صح أو خطأ."));

        // Fill-in-the-blank / short answer: an expected answer is required.
        RuleFor(x => x.CorrectAnswer)
            .NotEmpty()
            .When(x => x.QuestionType is BankQuestionType.FillBlank or BankQuestionType.ShortAnswer)
            .WithMessage(_ => ValidationMessages.L(
                "Enter the expected answer.",
                "أدخل الإجابة المتوقعة."));
    }
}
