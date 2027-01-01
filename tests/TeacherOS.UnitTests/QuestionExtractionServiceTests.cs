using TeacherOS.Application.Ai;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionExtractionServiceTests
{
    private readonly QuestionExtractionService _service = new(new CannedCompletionProvider());

    [Fact]
    public async Task ExtractFromText_QuotaExhausted_AndNothingReadable_PropagatesQuotaException()
    {
        // With nothing the layout reader can use either, the teacher must hear "try later",
        // not the generic "invalid JSON" error or a silent empty result.
        var service = new QuestionExtractionService(new QuotaExhaustedProvider());

        await Assert.ThrowsAsync<TeacherOS.Application.Common.AiQuotaExceededException>(
            () => service.ExtractFromTextAsync("Some prose about cells, with nothing being asked."));
    }

    [Fact]
    public async Task ExtractFromText_QuotaExhausted_ReadsTheRestByLayout_AfterOneCall()
    {
        var provider = new QuotaExhaustedProvider();
        var text = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"{i}. What is the meaning of term number {i}?\na) first b) second c) third"));

        var result = await new QuestionExtractionService(provider).ExtractFromTextAsync(text);

        Assert.Equal(60, result.Questions.Count);
        Assert.Equal(1, provider.Calls); // a spent budget is not hammered once per section
        Assert.True(result.UsedBuiltInReader);
    }

    [Fact]
    public async Task ExtractFromText_NoAiConfigured_ReadsTheRealDocument_NotSamples()
    {
        var service = new QuestionExtractionService(new StubCompletionProvider());

        var result = await service.ExtractFromTextAsync("1. What is the capital of Egypt?\na) Cairo\nb) Luxor\nAnswer: a");

        var question = Assert.Single(result.Questions);
        Assert.Equal("What is the capital of Egypt?", question.QuestionText);
        Assert.Equal("Cairo", Assert.Single(question.Choices, c => c.IsCorrect).Text);
        Assert.True(result.UsedBuiltInReader);
    }

    [Fact]
    public void BuildChunks_KeepsQuestionsWhole_AndSendsEachItsAnswer()
    {
        var questions = Enumerable.Range(1, 30).Select(i =>
            $"{i}. Question number {i}, long enough to fill a line of the paper?\na) one\nb) two\nc) three\nd) four");
        var key = string.Join("  ", Enumerable.Range(1, 30).Select(i => $"{i}) {"abcd"[i % 4]}"));

        var chunks = QuestionExtractionService.BuildChunks(string.Join("\n", questions) + "\nAnswer key\n" + key);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.Matches(@"^\d+\. Question", c));             // starts at a question
        Assert.All(chunks, c => Assert.Contains("d) four\n\nAnswer key:", c));       // ends after its options
        Assert.Contains("\n30) c", chunks[^1]);                                      // key entry travels along
        Assert.DoesNotContain("\n1) b", chunks[^1]);                                 // and only its own
    }

    [Fact]
    public async Task ExtractFromText_OversizeDocument_RejectedBeforeAnyModelCall()
    {
        // More sections than the per-document cap (60) → rejected up front so a runaway
        // upload can't fan out into dozens of calls and drain the daily token budget.
        var huge = string.Join("\n", Enumerable.Range(1, 61).Select(_ => new string('a', 1150)));
        var provider = new CountingProvider();
        var service = new QuestionExtractionService(provider);

        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(
            () => service.ExtractFromTextAsync(huge));
        Assert.Equal(0, provider.Calls); // no tokens spent
    }

    private sealed class QuotaExhaustedProvider : IAiCompletionProvider
    {
        public int Calls { get; private set; }

        public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
        {
            Calls++;
            throw new TeacherOS.Application.Common.AiQuotaExceededException();
        }
    }

    private sealed class CountingProvider : IAiCompletionProvider
    {
        public int Calls { get; private set; }

        public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new AiCompletion("""{"questions":[]}""", "test"));
        }
    }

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

        // The stub flags its MCQ with figure marker 1; the others carry none.
        Assert.Equal(new[] { 1 }, mcq.ImageMarkers);
        Assert.Empty(result.Questions[1].ImageMarkers);
        Assert.Empty(result.Questions[2].ImageMarkers);
    }

    [Fact]
    public void ParseExtractionJson_MapsImageMarkers_DistinctAndOrderPreserving()
    {
        const string json = """
            {"questions":[
              {"question":"Which organelle is shown?","questionType":"MCQ","imageMarkers":[2,2,1],"choices":[{"text":"Nucleus","isCorrect":true},{"text":"Ribosome","isCorrect":false}]},
              {"question":"No figure here.","questionType":"Essay"}
            ]}
            """;

        var questions = QuestionExtractionService.ParseExtractionJson(json);

        Assert.Equal(new[] { 2, 1 }, questions[0].ImageMarkers); // deduped, original order kept
        Assert.Empty(questions[1].ImageMarkers);                 // absent field → empty list
    }

    [Fact]
    public void ParseExtractionJson_StripsResidualMarkerText_FromQuestionAndChoices()
    {
        // The model is told to use "imageMarkers" — but if it still echoes the marker text
        // inline, it must be stripped so students never see [IMAGE:n] artifacts.
        const string json = """
            {"questions":[
              {"question":"[IMAGE:1] Look at the figure. [IMAGE:2] What does it show?","questionType":"MCQ","imageMarkers":[1,2],
               "choices":[{"text":"A cell [IMAGE:1]","isCorrect":true},{"text":"A wall","isCorrect":false},{"text":"[IMAGE:2]","isCorrect":false}]}
            ]}
            """;

        var question = Assert.Single(QuestionExtractionService.ParseExtractionJson(json));

        Assert.Equal("Look at the figure. What does it show?", question.QuestionText); // no doubled spaces left
        Assert.Equal(new[] { 1, 2 }, question.ImageMarkers);
        Assert.Equal(2, question.Choices.Count); // the marker-only choice is dropped entirely
        Assert.Equal("A cell", question.Choices[0].Text);
        Assert.Equal("A wall", question.Choices[1].Text);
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
