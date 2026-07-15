using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionExtractionServiceTests
{
    private readonly QuestionExtractionService _service = new(new StubCompletionProvider());

    [Fact]
    public async Task ExtractFromText_WithStubProvider_ReturnsStructuredQuestions()
    {
        var result = await _service.ExtractFromTextAsync("Some exam text with questions.");

        Assert.Equal(StubCompletionProvider.ModelName, result.ModelName);
        Assert.Equal(3, result.Questions.Count);

        var mcq = result.Questions[0];
        Assert.Equal(BankQuestionType.Mcq, mcq.QuestionType);
        Assert.Equal(4, mcq.Choices.Count);
        Assert.Single(mcq.Choices, c => c.IsCorrect);
        Assert.Equal(BloomLevel.Understand, mcq.BloomLevel);
        Assert.Contains("OOP", mcq.Tags);

        Assert.Equal(BankQuestionType.TrueFalse, result.Questions[1].QuestionType);
        Assert.Equal("true", result.Questions[1].CorrectAnswer);
    }

    [Fact]
    public async Task ExtractFromText_EmptyDocument_Throws()
    {
        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(
            () => _service.ExtractFromTextAsync("   "));
    }

    [Fact]
    public void ParseExtractionJson_ToleratesCodeFencesAndTypeSynonyms()
    {
        const string fenced = """
            ```json
            {"questions":[
              {"question":"2 + 2 = ?","questionType":"multiple choice","difficulty":"beginner","marks":0,"choices":[{"text":"4","isCorrect":true},{"text":"5","isCorrect":false}]},
              {"question":"Sort these steps.","questionType":"Sequencing","difficulty":"HARD","bloomLevel":"analysis","choices":[{"text":"a","isCorrect":false},{"text":"b","isCorrect":false}]}
            ]}
            ```
            """;

        var questions = QuestionExtractionService.ParseExtractionJson(fenced);

        Assert.Equal(2, questions.Count);
        Assert.Equal(BankQuestionType.Mcq, questions[0].QuestionType);
        Assert.Equal(QuestionDifficulty.Easy, questions[0].Difficulty);
        Assert.Equal(1, questions[0].Marks); // non-positive marks defaulted to 1
        Assert.Equal(BankQuestionType.Ordering, questions[1].QuestionType);
        Assert.Equal(QuestionDifficulty.Hard, questions[1].Difficulty);
        Assert.Equal(BloomLevel.Analyze, questions[1].BloomLevel);
    }

    [Fact]
    public void ParseExtractionJson_DropsBlankQuestions()
    {
        const string json = """{"questions":[{"question":"  ","questionType":"Essay"},{"question":"Real one","questionType":"Essay"}]}""";
        var questions = QuestionExtractionService.ParseExtractionJson(json);
        Assert.Equal("Real one", Assert.Single(questions).QuestionText);
    }
}
