using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionClassificationServiceTests
{
    private readonly QuestionClassificationService _service = new(new CannedCompletionProvider());

    private static ExtractedQuestionDto Question(string text, QuestionDifficulty difficulty, params string[] tags) =>
        new(text, BankQuestionType.Mcq, difficulty, 1, null, null, null, null, null, null, null, tags, [], []);

    [Fact]
    public async Task Classify_RefinesMetadata_AndMergesKeywordsIntoTags()
    {
        // The stub returns 3 classifications (index 0 → Hard/Analyze/120s/Polymorphism + keywords).
        var input = new[]
        {
            Question("What is polymorphism?", QuestionDifficulty.Easy, "OOP"),
            Question("Can a subclass override?", QuestionDifficulty.Medium),
            Question("Define encapsulation.", QuestionDifficulty.Medium),
        };

        var result = await _service.ClassifyAsync(input, "Grade level: Grade 11");

        var first = result[0];
        Assert.Equal(QuestionDifficulty.Hard, first.Difficulty);   // refined from Easy
        Assert.Equal(BloomLevel.Analyze, first.BloomLevel);
        Assert.Equal(120, first.EstimatedTimeSeconds);
        Assert.Equal("Polymorphism", first.Topic);
        Assert.Contains("OOP", first.Tags);                        // original tag kept
        Assert.Contains("inheritance", first.Tags);                // keyword merged in
    }

    [Fact]
    public async Task Classify_NoAiConfigured_LeavesQuestionsAlone()
    {
        // The stub's canned topics ("Polymorphism"…) must never be stamped onto real questions.
        var input = new[] { Question("ما عاصمة مصر؟", QuestionDifficulty.Medium) };

        Assert.Same(input, await new QuestionClassificationService(new StubCompletionProvider()).ClassifyAsync(input, null));
    }

    [Fact]
    public async Task Classify_LongDocument_IsSentInBatches()
    {
        // 30 questions → two calls; the canned reply refines the first three of each.
        var input = Enumerable.Range(1, 30).Select(i => Question($"Question {i}?", QuestionDifficulty.Medium)).ToList();

        var result = await _service.ClassifyAsync(input, null);

        Assert.Equal(input.Select(q => q.QuestionText), result.Select(q => q.QuestionText));
        Assert.Equal(QuestionDifficulty.Hard, result[0].Difficulty);
        Assert.Equal(QuestionDifficulty.Hard, result[25].Difficulty);
        Assert.Equal(QuestionDifficulty.Medium, result[24].Difficulty);
    }

    [Fact]
    public async Task Classify_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(await _service.ClassifyAsync([], null));
    }

    [Fact]
    public async Task Classify_LeavesTextTypeAndAnswerUntouched()
    {
        var input = new[]
        {
            new ExtractedQuestionDto("Is the sky blue?", BankQuestionType.TrueFalse,
                QuestionDifficulty.Easy, 1, "true", null, null, null, null, null, null, [], [], []),
        };

        var result = await _service.ClassifyAsync(input, null);

        Assert.Equal("Is the sky blue?", result[0].QuestionText);
        Assert.Equal(BankQuestionType.TrueFalse, result[0].QuestionType);
        Assert.Equal("true", result[0].CorrectAnswer);
    }
}
