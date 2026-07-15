using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

public interface IQuestionValidationService
{
    /// <summary>Checks extracted questions for structural problems before they reach review.</summary>
    QuestionValidationResult Validate(IReadOnlyList<ExtractedQuestionDto> questions);
}

/// <summary>
/// The "ValidationAgent": structural checks on extracted questions — empty text, missing
/// answers or options, non-positive marks — so the teacher review screen only surfaces
/// well-formed items. Pure and deterministic; no AI call.
/// </summary>
public sealed class QuestionValidationService : IQuestionValidationService
{
    public QuestionValidationResult Validate(IReadOnlyList<ExtractedQuestionDto> questions)
    {
        var issues = new List<QuestionValidationIssue>();

        for (var i = 0; i < questions.Count; i++)
        {
            var q = questions[i];

            if (string.IsNullOrWhiteSpace(q.QuestionText))
                issues.Add(new QuestionValidationIssue(i, nameof(q.QuestionText), "Question text is empty."));

            if (q.Marks <= 0)
                issues.Add(new QuestionValidationIssue(i, nameof(q.Marks), "Marks must be greater than zero."));

            switch (q.QuestionType)
            {
                case BankQuestionType.Mcq:
                    if (q.Choices.Count < 2)
                        issues.Add(new QuestionValidationIssue(i, nameof(q.Choices), "A multiple-choice question needs at least two options."));
                    if (!q.Choices.Any(c => c.IsCorrect))
                        issues.Add(new QuestionValidationIssue(i, nameof(q.Choices), "No option is marked correct."));
                    break;

                case BankQuestionType.TrueFalse:
                    if (q.CorrectAnswer is not ("true" or "false"))
                        issues.Add(new QuestionValidationIssue(i, nameof(q.CorrectAnswer), "A true/false question must have a correct answer of 'true' or 'false'."));
                    break;

                case BankQuestionType.Matching:
                case BankQuestionType.Ordering:
                    if (q.Choices.Count < 2)
                        issues.Add(new QuestionValidationIssue(i, nameof(q.Choices), "This question type needs at least two items."));
                    break;

                case BankQuestionType.FillBlank:
                case BankQuestionType.ShortAnswer:
                    if (string.IsNullOrWhiteSpace(q.CorrectAnswer))
                        issues.Add(new QuestionValidationIssue(i, nameof(q.CorrectAnswer), "An expected answer is missing."));
                    break;
            }
        }

        return new QuestionValidationResult(issues.Count == 0, issues);
    }
}
