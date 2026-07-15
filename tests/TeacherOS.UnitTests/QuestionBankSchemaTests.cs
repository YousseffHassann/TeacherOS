using Microsoft.EntityFrameworkCore;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionBankSchemaTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Subject _subject;

    public QuestionBankSchemaTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _subject = new Subject { TenantId = _tenantId, Name = "Programming" };
        _db.Context.Subjects.Add(_subject);
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task Question_WithChoicesTopicAndTags_RoundTrips()
    {
        var topic = new Topic { TenantId = _tenantId, SubjectId = _subject.Id, Name = "Polymorphism" };
        var tag = new Tag { TenantId = _tenantId, Name = "OOP" };
        _db.Context.AddRange(topic, tag);

        var doc = new DocumentUpload
        {
            TenantId = _tenantId, FileName = "midterm.pdf", StoragePath = "docs/x.pdf",
            DocumentType = DocumentType.Pdf, Status = DocumentProcessingStatus.Completed, ExtractedQuestionCount = 1
        };
        _db.Context.Add(doc);

        var question = new Question
        {
            TenantId = _tenantId,
            SubjectId = _subject.Id,
            TopicId = topic.Id,
            QuestionText = "What is polymorphism?",
            QuestionType = BankQuestionType.Mcq,
            Difficulty = QuestionDifficulty.Medium,
            Marks = 2,
            BloomLevel = BloomLevel.Understand,
            EstimatedTimeSeconds = 90,
            Source = QuestionSource.Extracted,
            ReviewStatus = QuestionReviewStatus.PendingReview,
            DocumentUploadId = doc.Id,
            Choices =
            {
                new QuestionChoice { ChoiceText = "Multiple forms", IsCorrect = true, DisplayOrder = 0 },
                new QuestionChoice { ChoiceText = "Inheritance", IsCorrect = false, DisplayOrder = 1 },
            },
            Tags = { new QuestionTag { TagId = tag.Id } },
        };
        _db.Context.Add(question);
        await _db.Context.SaveChangesAsync();

        _db.Context.ChangeTracker.Clear();
        var loaded = await _db.Context.Questions
            .Include(q => q.Choices)
            .Include(q => q.Tags)
            .Include(q => q.Topic)
            .Include(q => q.DocumentUpload)
            .SingleAsync(q => q.Id == question.Id);

        Assert.Equal(BankQuestionType.Mcq, loaded.QuestionType);
        Assert.Equal(QuestionReviewStatus.PendingReview, loaded.ReviewStatus);
        Assert.Equal(2, loaded.Choices.Count);
        Assert.Single(loaded.Choices, c => c.IsCorrect && c.ChoiceText == "Multiple forms");
        Assert.Equal(tag.Id, Assert.Single(loaded.Tags).TagId);
        Assert.Equal("Polymorphism", loaded.Topic!.Name);
        Assert.Equal("midterm.pdf", loaded.DocumentUpload!.FileName);
    }

    [Fact]
    public async Task Questions_AreTenantScopedByGlobalFilter()
    {
        var otherTenant = Guid.NewGuid();
        _db.Context.Add(new Question
        {
            TenantId = otherTenant, SubjectId = _subject.Id,
            QuestionText = "Belongs to another center", QuestionType = BankQuestionType.Essay
        });
        _db.Context.Add(new Question
        {
            TenantId = _tenantId, SubjectId = _subject.Id,
            QuestionText = "Mine", QuestionType = BankQuestionType.ShortAnswer
        });
        await _db.Context.SaveChangesAsync();

        var visible = await _db.Context.Questions.ToListAsync();
        Assert.Equal("Mine", Assert.Single(visible).QuestionText);
    }

    public void Dispose() => _db.Dispose();
}
