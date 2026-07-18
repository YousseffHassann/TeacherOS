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

    [Fact]
    public void ChunkText_ShortText_IsOneChunk()
    {
        var chunks = QuestionExtractionService.ChunkText("1. Q one?\n2. Q two?", 1200);
        Assert.Single(chunks);
    }

    [Fact]
    public void ChunkText_LargeDocument_SplitsAtLineBoundariesUnderTheBudget()
    {
        // 200 numbered lines — far past any single budget — must split into multiple
        // chunks, each within the limit and each ending on a whole line (no severed line).
        var text = string.Join("\n", Enumerable.Range(1, 200).Select(i => $"{i}. Question number {i} with four options a b c d?"));
        var chunks = QuestionExtractionService.ChunkText(text, 1200);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 1200));
        // Every original line survives intact across the chunks (none split mid-line).
        var linesBack = string.Join("\n", chunks).Replace("\n\n", "\n").Split('\n');
        Assert.Equal(200, linesBack.Length);
        Assert.Contains("1. Question number 1 with four options a b c d?", linesBack);
        Assert.Contains("200. Question number 200 with four options a b c d?", linesBack);
    }
}
