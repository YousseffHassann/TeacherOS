using TeacherOS.Application.Assessments;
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
        var examService = new ExamService(
            _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<Course>(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<ExamAttempt>(),
            _db.UnitOfWork, currentUser, new ExamPayloadValidator());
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
    public async Task Generate_SelectsOnlyApprovedQuestions()
    {
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.PendingReview);
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.Rejected);
        Add(BankQuestionType.ShortAnswer, QuestionDifficulty.Easy, correctAnswer: "x", status: QuestionReviewStatus.Approved);

        var exam = await _service.GenerateAsync(Request(total: 10)); // asks for more than approved

        Assert.Single(exam.Questions); // only the one approved question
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
