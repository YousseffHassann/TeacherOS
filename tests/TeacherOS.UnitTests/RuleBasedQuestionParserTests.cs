using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>The free (no AI, no key) question reader, on the layouts teachers actually type.</summary>
public class RuleBasedQuestionParserTests
{
    private static string? Correct(ExtractedQuestionDto q) => q.Choices.SingleOrDefault(c => c.IsCorrect)?.Text;

    [Fact]
    public void EnglishPaper_WithSections_ReadsEveryKind()
    {
        var questions = RuleBasedQuestionParser.Parse("""
            Unit 3 test                Name: ............
            Section A: Multiple choice
            1. Which planet is largest? (2 marks)
            A) Mars   B) Jupiter   C) Venus   D) Earth
            2. The value of 5 - 3 is
            a. 1
            b. 2 ✓
            c. 3
            3. Which are prime?
            (a) 2 (b) 4 (c) 5
            Answer: a, c
            Section B: State whether true or false
            1. The sun is a star. (   )
            2. Water boils at 50 C. (F)
            Section C: Complete the following:
            1. The capital of Egypt is ________ .
            Section D
            1. Explain why the sky is blue. (5 marks)
            ......................................
            2. Solve x + 4 = 9
            """);

        Assert.Equal(
            [BankQuestionType.Mcq, BankQuestionType.Mcq, BankQuestionType.Mcq, BankQuestionType.TrueFalse,
             BankQuestionType.TrueFalse, BankQuestionType.FillBlank, BankQuestionType.Essay, BankQuestionType.Mathematical],
            questions.Select(q => q.QuestionType));

        Assert.Equal("Which planet is largest?", questions[0].QuestionText);
        Assert.Equal(2, questions[0].Marks);
        Assert.Equal(["Mars", "Jupiter", "Venus", "Earth"], questions[0].Choices.Select(c => c.Text));
        Assert.DoesNotContain(questions[0].Choices, c => c.IsCorrect); // the paper doesn't say: never guessed
        Assert.Equal("2", Correct(questions[1]));                      // ticked option, tick removed
        Assert.Equal(["2", "5"], questions[2].Choices.Where(c => c.IsCorrect).Select(c => c.Text));
        Assert.Equal("The sun is a star.", questions[3].QuestionText); // empty bracket removed
        Assert.Null(questions[3].CorrectAnswer);
        Assert.Equal("false", questions[4].CorrectAnswer);
        Assert.Equal("Explain why the sky is blue.", questions[6].QuestionText); // no answer rule, no marks
        Assert.Equal(5, questions[6].Marks);
    }

    [Fact]
    public void ArabicPaper_KeyAtTheEnd_AnswersTheRightSection()
    {
        // Numbering restarts in every section, in the questions and in the key.
        var questions = RuleBasedQuestionParser.Parse("""
            السؤال الأول: ضع علامة (✓) أو (✗):
            ١- القلب عضو عضلي (    )
            ٢- الرئة تضخ الدم (    )
            السؤال الثاني: اختر الإجابة الصحيحة مما بين القوسين:
            ١- أكبر كوكب هو ........
            أ- المشتري     ب- المريخ     ج- الأرض     د- زحل
            ٢- عدد أضلاع المثلث (درجتان)
            أ) ٣
            ب) ٤
            ج) ٥
            السؤال الثالث: علل لما يأتي:
            ١- تبدو السماء زرقاء.
            السؤال الرابع: ما عاصمة مصر؟
            نموذج الإجابة
            السؤال الأول
            ١- ✓
            ٢- ✗ القلب هو الذي يضخ الدم
            السؤال الثاني
            ١- أ   ٢- أ
            السؤال الثالث
            ١- بسبب تشتت الضوء الأزرق
            """);

        Assert.Equal(6, questions.Count);
        Assert.Equal(["true", "false"], questions.Take(2).Select(q => q.CorrectAnswer));
        Assert.Equal("القلب هو الذي يضخ الدم", questions[1].Explanation);
        Assert.Equal("المشتري", Correct(questions[2]));
        Assert.Equal("3", Correct(questions[3]));
        Assert.Equal(2, questions[3].Marks);
        Assert.Equal((BankQuestionType.Essay, "بسبب تشتت الضوء الأزرق"), (questions[4].QuestionType, questions[4].CorrectAnswer));
        Assert.Equal((BankQuestionType.ShortAnswer, "ما عاصمة مصر؟"), (questions[5].QuestionType, questions[5].QuestionText));
    }

    [Fact]
    public void UnnumberedPaper_UsesQuestionMarksAndOptions()
    {
        var questions = RuleBasedQuestionParser.Parse("""
            What is the capital of France?
            a) Paris
            b) Rome
            Answer: a

            Who wrote Hamlet?
            Answer: Shakespeare
            Explanation: Written around 1600.

            She ____ to school every day.
            A. go
            B. goes
            """);

        Assert.Equal(3, questions.Count);
        Assert.Equal("Paris", Correct(questions[0]));
        Assert.Equal(("Shakespeare", "Written around 1600."), (questions[1].CorrectAnswer, questions[1].Explanation));
        Assert.Equal(2, questions[2].Choices.Count);
    }

    [Fact]
    public void OptionsWrittenAsNumbers_AreNotQuestions()
    {
        var questions = RuleBasedQuestionParser.Parse("1. Pick the noun\n1) run\n2) table\n3) quickly\n2. Pick the verb\n1) run\n2) table\n3) quickly\nAnswers: 1) 2  2) 1");

        Assert.Equal(2, questions.Count);
        Assert.Equal(3, questions[0].Choices.Count);
        Assert.Equal(["table", "run"], questions.Select(Correct));
    }

    [Fact]
    public void LetteredSubQuestions_StayOneWrittenQuestion()
    {
        var question = Assert.Single(RuleBasedQuestionParser.Parse(
            "1. Read the passage, then answer: a) Define osmosis. b) Explain how it differs from diffusion."));

        Assert.Equal(BankQuestionType.Essay, question.QuestionType);
        Assert.Empty(question.Choices);
        Assert.Contains("b) Explain how it differs from diffusion.", question.QuestionText);
    }

    [Fact]
    public void Figures_FollowTheirQuestion_AndOneAfterTheOptionsBelongsToTheNext()
    {
        var questions = RuleBasedQuestionParser.Parse(
            "1. What is shown? [IMAGE:1]\na) cell\nb) wall\n[IMAGE:2]\n2. Name the organ.\n3. [IMAGE:3]\na) heart b) lung");

        Assert.Equal([1], questions[0].ImageMarkers);
        Assert.Equal([2], questions[1].ImageMarkers);
        Assert.Equal([3], questions[2].ImageMarkers);
        Assert.DoesNotContain(questions, q => q.QuestionText.Contains("[IMAGE"));
        Assert.Equal(["cell", "wall"], questions[0].Choices.Select(c => c.Text));
    }

    [Theory]
    [InlineData("Lecture notes\n1. Introduction\n2. Cell structure\nThe cell is the basic unit of life.\n1 : 3 is a ratio")]
    [InlineData("Just a paragraph of prose. It asks nothing, and vitamin A. is mentioned once.")]
    [InlineData("")]
    public void NotAnExam_YieldsNothing(string text) => Assert.Empty(RuleBasedQuestionParser.Parse(text));

    [Fact]
    public void HostileInput_FinishesQuickly()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        RuleBasedQuestionParser.Parse("1. " + new string('(', 50_000) + "\n2. " + string.Concat(Enumerable.Repeat("a) ", 20_000)) + "\n3. " + new string('.', 50_000)
            + "\n4. choose " + string.Concat(Enumerable.Repeat("answer ", 5_000)) + "\n5. " + new string(' ', 50_000) + "x");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }
}
