using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Application.Knowledge;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Knowledge;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Deterministic embeddings: vector = char-frequency histogram, so texts that share
/// words are cosine-similar. Good enough to exercise retrieval ordering.</summary>
internal sealed class FakeEmbeddingProvider : IEmbeddingProvider
{
    public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default) =>
        Task.FromResult(Embed(text));

    public Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<EmbeddingResult>>(texts.Select(Embed).ToList());

    private static EmbeddingResult Embed(string text)
    {
        var vector = new float[64];
        foreach (var ch in text.ToLowerInvariant())
            vector[ch % 64] += 1;
        return new EmbeddingResult(vector, "fake-embed");
    }
}

internal sealed class FakeCompletionProvider : IAiCompletionProvider
{
    public string NextReply { get; set; } = "Grounded answer from the notes.";
    public AiPrompt? LastPrompt { get; private set; }

    public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        LastPrompt = prompt;
        return Task.FromResult(new AiCompletion(NextReply, "fake-model"));
    }
}

public class KnowledgeAskServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCompletionProvider _completions = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly FakeCurrentUser _user;
    private readonly Student _student;
    private readonly Course _course;
    private readonly Group _group;
    private readonly KnowledgeAskService _service;

    public KnowledgeAskServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var userId = Guid.NewGuid();
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = userId };
        _student = new Student
        {
            TenantId = _tenantId, UserId = userId, FirstName = "Ali", LastName = "T",
            EnrollmentDateUtc = _clock.UtcNow,
        };
        _course = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Physics" };
        _group = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "A" };
        _db.Context.AddRange(_student, _course, _group,
            new GroupStudent { GroupId = _group.Id, StudentId = _student.Id });
        _db.Context.SaveChanges();

        _service = new KnowledgeAskService(
            _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.Repo<KnowledgeChunk>(),
            _db.Repo<KnowledgeDocument>(), _db.Repo<KnowledgeQuestion>(),
            new FakeEmbeddingProvider(), _completions,
            new PaymentService(
                _db.Repo<TeacherOS.Domain.Payments.PaymentPlan>(),
                _db.Repo<TeacherOS.Domain.Payments.StudentSubscription>(),
                _db.Repo<TeacherOS.Domain.Payments.PaymentTransaction>(),
                _db.Repo<Student>(),
                _db.Repo<TeacherOS.Domain.Attendance.AttendanceRecord>(),
                _db.Repo<Group>(), _db.UnitOfWork,
                _user, _clock, new CreatePlanRequestValidator(), new RecordPaymentRequestValidator()),
            _db.UnitOfWork, _user, _clock, new AskRequestValidator());
    }

    private void SeedDocument(string fileName, params string[] chunkTexts)
    {
        var document = new KnowledgeDocument
        {
            TenantId = _tenantId, CourseId = _course.Id, FileName = fileName,
            StoragePath = "knowledge/x.pdf", Status = KnowledgeDocumentStatus.Ready,
            ChunkCount = chunkTexts.Length,
        };
        _db.Context.Add(document);
        var embedder = new FakeEmbeddingProvider();
        for (var i = 0; i < chunkTexts.Length; i++)
        {
            var vector = embedder.EmbedAsync(chunkTexts[i]).Result.Vector;
            _db.Context.Add(new KnowledgeChunk
            {
                KnowledgeDocumentId = document.Id, CourseId = _course.Id, Index = i,
                Text = chunkTexts[i], Embedding = KnowledgeVectors.Pack(vector),
            });
        }
        _db.Context.SaveChanges();
    }

    [Fact]
    public async Task Ask_WithMaterials_ReturnsGroundedAnswerWithSources()
    {
        SeedDocument("notes.pdf", "Newton's second law states F = ma.", "Cooking recipes for pasta.");

        var result = await _service.AskAsync(new AskRequest(_course.Id, "What is Newton's second law?"));

        Assert.True(result.Grounded);
        Assert.Equal("Grounded answer from the notes.", result.Answer);
        Assert.Contains("notes.pdf", result.Sources);
        // The retrieved excerpt made it into the prompt.
        Assert.Contains("F = ma", _completions.LastPrompt!.User);
    }

    [Fact]
    public async Task Ask_ModelSaysNotInMaterials_ReturnsFriendlyRefusal()
    {
        SeedDocument("notes.pdf", "Newton's second law states F = ma.");
        _completions.NextReply = "NOT_IN_MATERIALS";

        var result = await _service.AskAsync(new AskRequest(_course.Id, "Who won the world cup?"));

        Assert.False(result.Grounded);
        Assert.Empty(result.Sources);
        Assert.DoesNotContain("NOT_IN_MATERIALS", result.Answer);
    }

    [Fact]
    public async Task Ask_NoMaterials_RefusesWithoutCallingModel()
    {
        var result = await _service.AskAsync(new AskRequest(_course.Id, "What is inertia?"));

        Assert.False(result.Grounded);
        Assert.Null(_completions.LastPrompt);
    }

    [Fact]
    public async Task Ask_NotEnrolled_IsForbidden()
    {
        var otherCourse = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Chemistry" };
        _db.Context.Add(otherCourse);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _service.AskAsync(new AskRequest(otherCourse.Id, "What is a mole?")));
    }

    [Fact]
    public async Task Ask_SoftDeletedDocument_IsInvisible()
    {
        SeedDocument("old.pdf", "Newton's second law states F = ma.");
        var document = _db.Context.Set<KnowledgeDocument>().Single();
        document.IsDeleted = true;
        _db.Context.SaveChanges();

        var result = await _service.AskAsync(new AskRequest(_course.Id, "What is Newton's second law?"));

        Assert.False(result.Grounded); // no visible materials -> refusal without model call
        Assert.Null(_completions.LastPrompt);
    }

    [Fact]
    public async Task History_ReturnsOwnQuestionsNewestFirst()
    {
        SeedDocument("notes.pdf", "Newton's second law states F = ma.");
        await _service.AskAsync(new AskRequest(_course.Id, "first question"));
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await _service.AskAsync(new AskRequest(_course.Id, "second question"));

        var history = await _service.GetMyHistoryAsync();

        Assert.Equal(2, history.Count);
        Assert.Equal("second question", history[0].Question);
    }

    [Fact]
    public async Task MyCourses_FlagsMaterialAvailability()
    {
        SeedDocument("notes.pdf", "content");

        var courses = await _service.GetMyCoursesAsync();

        var course = Assert.Single(courses);
        Assert.Equal("Physics", course.Title);
        Assert.True(course.HasMaterials);
    }

    public void Dispose() => _db.Dispose();
}
