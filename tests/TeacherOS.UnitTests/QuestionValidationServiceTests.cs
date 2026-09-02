using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionValidationServiceTests
{
    private readonly QuestionValidationService _service = new();

    private static ExtractedQuestionDto Q(
        BankQuestionType type, string text = "A question?", decimal marks = 1,
        string? correct = null, params ExtractedChoiceDto[] choices) =>
        new(text, type, QuestionDifficulty.Medium, marks, correct, null, null, null, null, null, null, [], choices, []);

    [Fact]
    public void ValidMcq_And_ValidTrueFalse_PassCleanly()
    {
        var result = _service.Validate([
            Q(BankQuestionType.Mcq, choices: [new("A", true), new("B", false)]),
            Q(BankQuestionType.TrueFalse, correct: "false"),
        ]);

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Mcq_WithoutCorrectOption_OrTooFewOptions_IsFlagged()
    {
        var result = _service.Validate([Q(BankQuestionType.Mcq, choices: [new("Only option", false)])]);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, x => x.Message.Contains("at least two options"));
        Assert.Contains(result.Issues, x => x.Message.Contains("No option is marked correct"));
    }

    [Fact]
    public void TrueFalse_WithoutBooleanAnswer_IsFlagged()
    {
        var result = _service.Validate([Q(BankQuestionType.TrueFalse, correct: "maybe")]);
        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, x => x.Field == "CorrectAnswer");
    }

    [Fact]
    public void EmptyText_NonPositiveMarks_AndMissingShortAnswer_AreFlaggedWithIndex()
    {
        var result = _service.Validate([
            Q(BankQuestionType.Essay, text: "  ", marks: 0),
            Q(BankQuestionType.ShortAnswer, correct: null),
        ]);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, x => x.QuestionIndex == 0 && x.Field == "QuestionText");
        Assert.Contains(result.Issues, x => x.QuestionIndex == 0 && x.Field == "Marks");
        Assert.Contains(result.Issues, x => x.QuestionIndex == 1 && x.Field == "CorrectAnswer");
    }
}
