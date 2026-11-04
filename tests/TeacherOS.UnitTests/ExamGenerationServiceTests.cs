using Microsoft.Extensions.Options;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

public class ExamGenerationServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Subject _subject;
    private readonly Course _course;
    private readonly ExamGenerationService _service;

    public ExamGenerationServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _subject = new Subject { TenantId = _tenantId, Name = "Programming" };
        _course = new Course { TenantId = _tenantId, SubjectId = _subject.Id, Title = "Programming 101" };
        _db.Context.AddRange(_subject, _course);
        _db.Context.SaveChanges();

        var currentUser = new FakeCurrentUser { TenantId = _tenantId };
        var storage = new FakeFileStorage();
        var examService = new ExamService(
            _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<ExamQuestionImage>(), _db.Repo<Course>(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<ExamAttempt>(),
            _db.Repo<Question>(),
            new TeacherOS.Application.Mastery.TopicService(_db.Repo<Topic>(), _db.Repo<Course>()),
            new QuestionImageFileCleaner(_db.Repo<QuestionImage>(), _db.Repo<ExamQuestionImage>(), storage),
            storage, new FakeStreamTokenService(),
            _db.UnitOfWork, currentUser, new ExamPayloadValidator(), new FakeClock(), Options.Create(new AppOptions()));
        _service = new ExamGenerationService(_db.Repo<Question>(), examService, new GenerateExamRequestValidator());
    }

    private Question Add(BankQuestionType type, QuestionDifficulty difficulty,
        string? correctAnswer = null, QuestionReviewStatus status = QuestionReviewStatus.Approved,
        params (string Text, bool Correct)[] choices)
    {
        var question = new Question
        {
            TenantId = _tenantId, SubjectId = _subject.Id, QuestionText = $"{type} {Guid.NewGuid():N}",
            QuestionType = type, Difficulty = difficulty, Marks = 2, CorrectAnswer = correctAnswer, ReviewStatus = status,
        };
        for (var i = 0; i < choices.Length; i++)
            question.Choices.Add(new QuestionChoice { ChoiceText = choices[i].Text, IsCorrect = choices[i].Correct, DisplayOrder = i });
        _db.Context.Add(question);
        _db.Context.SaveChanges();
        return question;
    }

    private GenerateExamRequest Request(int? total = null, int? easy = null, int? medium = null, int? hard = null,
        IReadOnlyList<Guid>? topicIds = null) =>
        new(_course.Id, null, "Generated exam", 45, _subject.Id, topicIds, total, easy, medium, hard);

    [Fact]
    public async Task Generate_WithDistribution_SelectsPerDifficulty_AndMapsTypes()
    {
        for (var i = 0; i < 3; i++) Add(BankQuestionType.Mcq, QuestionDifficulty.Easy, choices: [("A", true), ("B", false)]);
        for (var i = 0; i < 3; i++) Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Medium, correctAnswer: "answer");
        for (var i = 0; i < 2; i++) Add(BankQuestionType.TrueFalse, QuestionDifficulty.Hard, correctAnswer: "true");

        var exam = await _service.GenerateAsync(Request(easy: 2, medium: 2, hard: 1));

        Assert.Equal(5, exam.Questions.Count);
        Assert.Equal(AssessmentStatus.Draft, exam.Status);
        Assert.Equal(2, exam.Questions.Count(q => q.QuestionType == QuestionType.Mcq));
        Assert.Equal(2, exam.Questions.Count(q => q.QuestionType == QuestionType.ShortAnswer));
        Assert.Equal(1, exam.Questions.Count(q => q.QuestionType == QuestionType.TrueFalse));
        Assert.All(exam.Questions.Where(q => q.QuestionType == QuestionType.Mcq),
            q => Assert.Equal(2, q.Options.Count));
    }

    [Fact]
    public async Task Generate_MultiCorrectMcq_DegradesToEssay()
    {
        Add(BankQuestionType.Mcq, QuestionDifficulty.Medium, choices: [("A", true), ("B", true), ("C", false)]);

        var exam = await _service.GenerateAsync(Request(total: 1));

        var only = Assert.Single(exam.Questions);
        Assert.Equal(QuestionType.Essay, only.QuestionType); // can't be a single-answer MCQ
        Assert.Contains("A", only.QuestionText); // options folded into the prompt
    }

    [Fact]
    public async Task Generate_ManualOrdering_BecomesAnOrderingQuestion_InTheBankSequence()
    {
        Add(BankQuestionType.Ordering, QuestionDifficulty.Medium, choices: [("Egg", false), ("Larva", false), ("Adult", false)]);

        var exam = await _service.GenerateAsync(Request(total: 1));

        var only = Assert.Single(exam.Questions);
        Assert.Equal(QuestionType.Ordering, only.QuestionType);
        Assert.Equal(["Egg", "Larva", "Adult"], only.Options.OrderBy(o => o.SortOrder).Select(o => o.OptionText));
    }

    [Fact]
    public async Task Generate_ExtractedOrdering_StillDegradesToEssay()
    {
        // A document prints the items scrambled; that list must not become the answer key.
        var question = Add(BankQuestionType.Ordering, QuestionDifficulty.Medium, choices: [("Larva", false), ("Egg", false)]);
        question.Source = QuestionSource.Extracted;
        _db.Context.SaveChanges();

        var exam = await _service.GenerateAsync(Request(total: 1));

        Assert.Equal(QuestionType.Essay, Assert.Single(exam.Questions).QuestionType);
    }

    [Fact]
    public async Task Generate_SelectsOnlyApprovedQuestions()
    {
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.PendingReview);
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.Rejected);
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.Approved);

        var exam = await _service.GenerateAsync(Request(total: 10)); // asks for more than approved

        Assert.Single(exam.Questions); // only the one approved question
    }

    [Fact]
    public async Task Generate_CopiesBankQuestionImages()
    {
        var question = Add(BankQuestionType.Mcq, QuestionDifficulty.Easy, choices: [("A", true), ("B", false)]);
        // Explicit DbSet add: on a tracked parent, navigation discovery would mark the
        // client-id'd child Modified instead of Added.
        var bankImage = new QuestionImage
        {
            QuestionId = question.Id, StoragePath = "question-images/fig.png", Caption = "The figure", DisplayOrder = 1
        };
        _db.Context.QuestionImages.Add(bankImage);
        _db.Context.SaveChanges();

        var exam = await _service.GenerateAsync(Request(total: 1));

        var dto = Assert.Single(exam.Questions);
        var image = Assert.Single(dto.Images);
        Assert.Equal("The figure", image.Caption);

        var row = Assert.Single(_db.Context.ExamQuestionImages.ToList());
        Assert.NotEqual(bankImage.Id, row.Id); // a fresh exam-side snapshot row…
        Assert.Equal("question-images/fig.png", row.StoragePath); // …copying the path, sharing the file
    }

    [Fact]
    public async Task Generate_EssayDegradation_KeepsImages()
    {
        // Multi-correct MCQ degrades to Essay; its figure must survive the degradation.
        var question = Add(BankQuestionType.Mcq, QuestionDifficulty.Medium, choices: [("A", true), ("B", true), ("C", false)]);
        _db.Context.QuestionImages.Add(new QuestionImage
        {
            QuestionId = question.Id, StoragePath = "question-images/deg.png", DisplayOrder = 1
        });
        _db.Context.SaveChanges();

        var exam = await _service.GenerateAsync(Request(total: 1));

        var only = Assert.Single(exam.Questions);
        Assert.Equal(QuestionType.Essay, only.QuestionType);
        Assert.Single(only.Images);
    }

    [Fact]
    public async Task Generate_NoApprovedQuestions_Throws()
    {
        Add(BankQuestionType.Essay, QuestionDifficulty.Easy, status: QuestionReviewStatus.PendingReview);

        await Assert.ThrowsAsync<TeacherOS.Application.Common.ConflictException>(
            () => _service.GenerateAsync(Request(total: 5)));
    }

    public void Dispose() => _db.Dispose();
}
