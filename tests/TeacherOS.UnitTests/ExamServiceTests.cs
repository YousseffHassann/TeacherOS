using TeacherOS.Application.Assessments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using Xunit;

namespace TeacherOS.UnitTests;

public class ExamServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly ExamService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Course _course;

    public ExamServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Biology" };
        _course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Grade 11 Biology" };
        _db.Context.AddRange(subject, _course);
        _db.Context.SaveChanges();

        _service = new ExamService(
            _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<Course>(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<ExamAttempt>(),
            _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId },
            new ExamPayloadValidator());
    }

    private ExamPayload Payload(params ExamQuestionPayload[] questions) => new(
        _course.Id, null, "Midterm", null, 90,
        new DateTime(2026, 7, 31, 2, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 7, 31, 4, 0, 0, DateTimeKind.Utc),
        AssessmentStatus.Published, questions);

    private static ExamQuestionPayload TrueFalse(string text) =>
        new(QuestionType.TrueFalse, text, 1, "true", null, []);

    [Fact]
    public async Task Update_CanAddQuestionsToExamCreatedWithoutAny()
    {
        // Regression: new questions added via the tracked exam's navigation were
        // tracked as Modified (client-generated ids) — UPDATE hit 0 rows and threw.
        var created = await _service.CreateAsync(Payload());

        var updated = await _service.UpdateAsync(created.Id, Payload(TrueFalse("نانانان")));

        var question = Assert.Single(updated.Questions);
        Assert.Equal(QuestionType.TrueFalse, question.QuestionType);
        Assert.Equal("نانانان", question.QuestionText);
    }

    [Fact]
    public async Task Update_ReplacesExistingQuestions()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("old question")));

        var updated = await _service.UpdateAsync(
            created.Id, Payload(TrueFalse("first"), TrueFalse("second")));

        Assert.Equal(2, updated.Questions.Count);
        Assert.DoesNotContain(updated.Questions, q => q.QuestionText == "old question");
        // The replaced question is really gone, not orphaned.
        Assert.Equal(2, _db.Context.ExamQuestions.Count());
    }

    public void Dispose() => _db.Dispose();
}
