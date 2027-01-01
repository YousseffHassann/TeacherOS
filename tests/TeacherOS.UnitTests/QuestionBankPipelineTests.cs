using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using TeacherOS.Infrastructure.Documents;
using TeacherOS.Infrastructure.Storage;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Fake progress sink capturing the pipeline's status broadcasts.</summary>
public sealed class FakeDocumentProcessingNotifier : IDocumentProcessingNotifier
{
    public List<DocumentProcessingUpdate> Updates { get; } = [];

    public Task NotifyAsync(Guid tenantId, DocumentProcessingUpdate update, CancellationToken ct = default)
    {
        Updates.Add(update);
        return Task.CompletedTask;
    }
}

/// <summary>OCR provider that always fails — used to exercise the pipeline's failure path.</summary>
public sealed class ThrowingOcrProvider : IOcrProvider
{
    public Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default) =>
        throw new InvalidOperationException("OCR failed.");
}

/// <summary>Extractor whose rich path yields two figures: marker 1 (which the stub extraction
/// assigns to its MCQ via "imageMarkers":[1]) and marker 2, which no question ever claims —
/// exercising both the attach path and the unclaimed-file cleanup.</summary>
public sealed class ImageSupplyingExtractor : IDocumentTextExtractor
{
    public static readonly byte[] ClaimedPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    public static readonly byte[] UnclaimedPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9];

    public Task<string> ExtractTextAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default) =>
        Task.FromResult("Q1. What does the figure show? [IMAGE:1]");

    public Task<DocumentExtractionResult> ExtractAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default) =>
        Task.FromResult(new DocumentExtractionResult(
            "Q1. What does the figure show? [IMAGE:1] [IMAGE:2]",
            [new ExtractedDocumentImage(1, ClaimedPng, ".png"), new ExtractedDocumentImage(2, UnclaimedPng, ".png")]));
}

public class QuestionBankPipelineTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Subject _subject;
    private readonly string _storageRoot;
    private readonly LocalFileStorage _storage;
    private readonly QuestionBankService _bank;
    private readonly QuestionSemanticService _semantic;
    private readonly FakeDocumentProcessingNotifier _notifier = new();
    private readonly DocumentIngestionService _ingestion;

    public QuestionBankPipelineTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _subject = new Subject { TenantId = _tenantId, Name = "Programming" };
        _db.Context.Subjects.Add(_subject);
        _db.Context.SaveChanges();

        _storageRoot = Path.Combine(Path.GetTempPath(), "teacheros-qbank-" + Guid.NewGuid().ToString("N"));
        _storage = new LocalFileStorage(Options.Create(new StorageOptions { RootPath = _storageRoot }));

        var currentUser = new FakeCurrentUser { TenantId = _tenantId };
        _semantic = new QuestionSemanticService(new StubEmbeddingProvider(), _db.Repo<Question>());
        _bank = new QuestionBankService(
            _db.Repo<Question>(), _db.Repo<QuestionImage>(), _db.Repo<Topic>(), _db.Repo<Tag>(),
            _db.Repo<DocumentUpload>(), _db.Repo<Subject>(), _storage, new FakeStreamTokenService(),
            new QuestionImageFileCleaner(
                _db.Repo<QuestionImage>(), _db.Repo<TeacherOS.Domain.Assessments.ExamQuestionImage>(), _storage),
            _db.UnitOfWork, currentUser, new CreateQuestionRequestValidator(), _semantic,
            Options.Create(new AppOptions()), NullLogger<QuestionBankService>.Instance);

        _ingestion = Ingestion(new DocumentTextExtractor(new CannedOcrProvider()));
    }

    private DocumentIngestionService Ingestion(IDocumentTextExtractor extractor) =>
        new(_db.Repo<DocumentUpload>(), _storage, extractor,
            new QuestionExtractionService(new CannedCompletionProvider()),
            new QuestionClassificationService(new CannedCompletionProvider()),
            new QuestionValidationService(), _semantic, _bank, _db.UnitOfWork, _notifier);

    private async Task<DocumentUploadDto> UploadTextAsync(string content, DocumentType type = DocumentType.Text, string fileName = "exam.txt")
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await _bank.CreateUploadAsync(stream, fileName, type, stream.Length, _subject.Id, "Grade 11");
    }

    [Fact]
    public async Task FullPipeline_ExtractsSavesAndBroadcastsProgress()
    {
        var doc = await UploadTextAsync("Q1. Define polymorphism. Q2. True or false...");

        await _ingestion.ProcessAsync(doc.Id);

        // Document ends ready for review with the extracted count recorded.
        var reloaded = await _bank.GetDocumentAsync(doc.Id);
        Assert.Equal(DocumentProcessingStatus.ReadyForReview, reloaded.Status);
        Assert.Equal(3, reloaded.ExtractedQuestionCount);

        // Progress was broadcast in order, ending at ReadyForReview.
        var statuses = _notifier.Updates.Select(u => u.Status).ToList();
        Assert.Equal(DocumentProcessingStatus.Parsing, statuses[0]);
        Assert.Contains(DocumentProcessingStatus.Extracting, statuses);
        Assert.Contains(DocumentProcessingStatus.Validating, statuses);
        Assert.Equal(DocumentProcessingStatus.ReadyForReview, statuses[^1]);

        // Questions are persisted as pending review, linked to the document, with topics/tags.
        var saved = await _db.Context.Questions
            .Include(q => q.Tags).Include(q => q.Choices)
            .Where(q => q.DocumentUploadId == doc.Id).ToListAsync();
        Assert.Equal(3, saved.Count);
        Assert.All(saved, q => Assert.Equal(QuestionReviewStatus.PendingReview, q.ReviewStatus));
        Assert.All(saved, q => Assert.Equal(QuestionSource.Extracted, q.Source));
        Assert.All(saved, q => Assert.Equal(_subject.Id, q.SubjectId));
        Assert.Contains(saved, q => q.QuestionType == BankQuestionType.Mcq && q.Choices.Count == 4);
        // The correct answer for non-choice types is preserved (not dropped on save).
        Assert.Contains(saved, q => q.QuestionType == BankQuestionType.TrueFalse && q.CorrectAnswer == "true");
        Assert.Contains(saved, q => q.QuestionType == BankQuestionType.ShortAnswer && !string.IsNullOrEmpty(q.CorrectAnswer));
        Assert.True(await _db.Context.Topics.AnyAsync(t => t.Name == "Polymorphism"));
        Assert.True(await _db.Context.Tags.AnyAsync(t => t.Name == "OOP"));
        // Every saved question carries its embedding for dedup + semantic search.
        Assert.All(saved, q => Assert.NotNull(q.Embedding));
        Assert.All(saved, q => Assert.Equal(StubEmbeddingProvider.ModelName, q.EmbeddingModel));
    }

    [Fact]
    public async Task Pipeline_DetectsDuplicatesAcrossDocuments()
    {
        var docA = await UploadTextAsync("first exam");
        await _ingestion.ProcessAsync(docA.Id);
        Assert.Equal(3, await _db.Context.Questions.CountAsync());

        // The stub extracts the same 3 questions from any text, so doc B is a full duplicate.
        var docB = await UploadTextAsync("second exam");
        await _ingestion.ProcessAsync(docB.Id);

        Assert.Equal(0, await _db.Context.Questions.CountAsync(q => q.DocumentUploadId == docB.Id));
        Assert.Equal(3, await _db.Context.Questions.CountAsync()); // still only doc A's
        var docBReloaded = await _bank.GetDocumentAsync(docB.Id);
        Assert.Equal(DocumentProcessingStatus.Completed, docBReloaded.Status);
        Assert.Contains("already exist", docBReloaded.StatusDetail!);
    }

    [Fact]
    public async Task SemanticSearch_RanksBySimilarityToQuery()
    {
        var doc = await UploadTextAsync("exam");
        await _ingestion.ProcessAsync(doc.Id);

        var results = await _semantic.SemanticSearchAsync("What is polymorphism in OOP?", _subject.Id, 5);

        Assert.NotEmpty(results.Items);
        Assert.Contains("polymorphism", results.Items[0].QuestionText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pipeline_RerunReplacesQuestions_NoDuplicates()
    {
        var doc = await UploadTextAsync("questions");
        await _ingestion.ProcessAsync(doc.Id);
        await _ingestion.ProcessAsync(doc.Id); // simulates a Hangfire retry / re-enqueue

        // Idempotent: the second run replaces rather than duplicates.
        var count = await _db.Context.Questions.CountAsync(q => q.DocumentUploadId == doc.Id);
        Assert.Equal(3, count);
    }

    [Fact]
    public async Task Pipeline_ImageDocument_IsTranscribedByOcrThenExtracted()
    {
        var doc = await UploadTextAsync("scanned image bytes", DocumentType.Image, "scan.png");

        await _ingestion.ProcessAsync(doc.Id); // stub OCR → text → extraction

        var reloaded = await _bank.GetDocumentAsync(doc.Id);
        Assert.Equal(DocumentProcessingStatus.ReadyForReview, reloaded.Status);
        Assert.Equal(3, reloaded.ExtractedQuestionCount);
    }

    [Fact]
    public async Task Pipeline_OcrFailure_MarksDocumentFailed()
    {
        var ingestion = Ingestion(new DocumentTextExtractor(new ThrowingOcrProvider()));
        var doc = await UploadTextAsync("scanned bytes", DocumentType.Image, "scan.png");

        await Assert.ThrowsAsync<InvalidOperationException>(() => ingestion.ProcessAsync(doc.Id));

        var reloaded = await _bank.GetDocumentAsync(doc.Id);
        Assert.Equal(DocumentProcessingStatus.Failed, reloaded.Status);
        Assert.Equal(DocumentProcessingStatus.Failed, _notifier.Updates[^1].Status);
    }

    [Fact]
    public async Task Pipeline_ExtractorFigure_AttachesToFlaggedQuestion_AndUnclaimedFileIsRemoved()
    {
        var ingestion = Ingestion(new ImageSupplyingExtractor());
        var doc = await UploadTextAsync("exam with a figure");

        await ingestion.ProcessAsync(doc.Id);

        var saved = await _db.Context.Questions.Include(q => q.Images)
            .Where(q => q.DocumentUploadId == doc.Id).ToListAsync();
        Assert.Equal(3, saved.Count); // stub counts unchanged

        // Only the MCQ carries "imageMarkers":[1] in the stub output — it gets the row.
        var mcq = saved.Single(q => q.QuestionType == BankQuestionType.Mcq);
        var image = Assert.Single(mcq.Images);
        Assert.StartsWith("question-images", image.StoragePath);
        Assert.EndsWith(".png", image.StoragePath);
        Assert.Equal(0, image.DisplayOrder);
        Assert.True(_storage.Exists(image.StoragePath));
        Assert.Equal(
            ImageSupplyingExtractor.ClaimedPng,
            await File.ReadAllBytesAsync(_storage.GetPhysicalPath(image.StoragePath)));
        Assert.All(saved.Where(q => q.QuestionType != BankQuestionType.Mcq), q => Assert.Empty(q.Images));

        // Marker 2 was stored during parsing but claimed by nobody — its file is cleaned up,
        // leaving exactly the one claimed figure on disk.
        Assert.Single(Directory.GetFiles(Path.Combine(_storageRoot, "question-images")));
    }

    [Fact]
    public async Task Pipeline_RerunWithFigures_ReplacesImageRows_AndLeavesNoOrphanedFiles()
    {
        var ingestion = Ingestion(new ImageSupplyingExtractor());
        var doc = await UploadTextAsync("figure exam");

        await ingestion.ProcessAsync(doc.Id);
        await ingestion.ProcessAsync(doc.Id); // simulates a Hangfire retry / re-enqueue

        // Idempotent for figures too: one row for the re-saved question, and the first
        // run's file was ref-count-deleted once its row went away — no orphans pile up.
        Assert.Equal(1, await _db.Context.QuestionImages.CountAsync());
        var image = await _db.Context.QuestionImages.SingleAsync();
        Assert.True(_storage.Exists(image.StoragePath));
        Assert.Single(Directory.GetFiles(Path.Combine(_storageRoot, "question-images")));
    }

    [Fact]
    public async Task Search_And_Review_WorkAcrossReviewStatuses()
    {
        var doc = await UploadTextAsync("questions");
        await _ingestion.ProcessAsync(doc.Id);

        // Everything starts pending; approving one moves it to Approved.
        var pending = await _bank.SearchAsync(new QuestionSearchRequest(ReviewStatus: QuestionReviewStatus.PendingReview));
        Assert.Equal(3, pending.TotalCount);

        await _bank.ReviewAsync(pending.Items[0].Id, approve: true);

        var approved = await _bank.SearchAsync(new QuestionSearchRequest(ReviewStatus: QuestionReviewStatus.Approved));
        Assert.Equal(1, approved.TotalCount);

        // Detail carries choices and tags.
        var detail = await _bank.GetAsync(pending.Items.First(i => i.QuestionType == BankQuestionType.Mcq).Id);
        Assert.Equal(4, detail.Choices.Count);
        Assert.Contains("OOP", detail.Tags);
    }

    private DocumentIngestionService FreeIngestion() =>
        new(_db.Repo<DocumentUpload>(), _storage, new DocumentTextExtractor(new UnavailableOcrProvider()),
            new QuestionExtractionService(new StubCompletionProvider()),
            new QuestionClassificationService(new StubCompletionProvider()),
            new QuestionValidationService(), _semantic, _bank, _db.UnitOfWork, _notifier);

    [Fact]
    public async Task FreePipeline_NoKey_SavesTheDocumentsOwnQuestions_AndKeepsNearTwins()
    {
        // The two long statements differ by one word, the two sums by one sign: all are different
        // questions, though an offline word-count vector scores them as duplicates.
        var doc = await UploadTextAsync("""
            1. What is 5 + 3 ?
            2. What is 5 - 3 ?
            3. True or false: the human heart has four separate chambers that pump blood through arteries and veins around the whole body every single minute
            4. True or false: the human heart has five separate chambers that pump blood through arteries and veins around the whole body every single minute
            5. What is 5 + 3 ?
            """);

        await FreeIngestion().ProcessAsync(doc.Id);

        var reloaded = await _bank.GetDocumentAsync(doc.Id);
        Assert.Equal(DocumentProcessingStatus.ReadyForReview, reloaded.Status);
        Assert.Equal(4, reloaded.ExtractedQuestionCount); // only the exact repeat is dropped
        Assert.Contains("read without AI", reloaded.StatusDetail!);
        Assert.False(await _db.Context.Questions.AnyAsync(q => q.QuestionText.Contains("SAMPLE")));
    }

    [Fact]
    public async Task FreePipeline_Photo_FailsWithAClearReason_AndSavesNothing()
    {
        var doc = await UploadTextAsync("photo bytes", DocumentType.Image, "scan.png");

        await Assert.ThrowsAsync<ConflictException>(() => FreeIngestion().ProcessAsync(doc.Id));

        Assert.Contains("needs an AI key", (await _bank.GetDocumentAsync(doc.Id)).StatusDetail!);
        Assert.Equal(0, await _db.Context.Questions.CountAsync());
    }

    [Fact]
    public async Task SetAnswer_FillsInWhatThePaperDidNotSay()
    {
        var doc = await UploadTextAsync("1. Largest planet?\na) Mars\nb) Jupiter\n2. True or false: the sun is a star.\n3. Who wrote Hamlet?");
        await FreeIngestion().ProcessAsync(doc.Id);
        var ids = await _db.Context.Questions.Select(q => new { q.Id, q.QuestionType }).ToDictionaryAsync(q => q.QuestionType, q => q.Id);
        var mcq = await _bank.GetAsync(ids[BankQuestionType.Mcq]);
        Assert.DoesNotContain(mcq.Choices, c => c.IsCorrect); // never guessed

        var answered = await _bank.SetAnswerAsync(mcq.Id, new SetQuestionAnswerRequest([mcq.Choices[1].Id], null));
        Assert.Equal("Jupiter", Assert.Single(answered.Choices, c => c.IsCorrect).ChoiceText);
        Assert.Equal("true", (await _bank.SetAnswerAsync(ids[BankQuestionType.TrueFalse], new SetQuestionAnswerRequest(null, "True"))).CorrectAnswer);
        Assert.Equal("Shakespeare", (await _bank.SetAnswerAsync(ids[BankQuestionType.ShortAnswer], new SetQuestionAnswerRequest(null, " Shakespeare "))).CorrectAnswer);

        await Assert.ThrowsAsync<ConflictException>(() => _bank.SetAnswerAsync(mcq.Id, new SetQuestionAnswerRequest([Guid.NewGuid()], null)));
        await Assert.ThrowsAsync<ConflictException>(() => _bank.SetAnswerAsync(ids[BankQuestionType.TrueFalse], new SetQuestionAnswerRequest(null, "maybe")));
    }

    [Fact]
    public async Task CreateManual_SavesApprovedQuestionWithChoicesTopicTagsAndEmbedding()
    {
        var request = new CreateQuestionRequest(
            SubjectId: _subject.Id,
            QuestionText: "Which keyword defines a base class in C#?",
            QuestionType: BankQuestionType.Mcq,
            Difficulty: QuestionDifficulty.Medium,
            Marks: 2,
            CorrectAnswer: null,
            Explanation: "A class others derive from.",
            EstimatedTimeSeconds: 60,
            BloomLevel: BloomLevel.Understand,
            GradeLevel: "Grade 11",
            TopicName: "Inheritance",
            Tags: ["OOP", "C#"],
            Choices:
            [
                new CreateQuestionChoiceDto("class", true),
                new CreateQuestionChoiceDto("struct", false),
                new CreateQuestionChoiceDto("interface", false),
            ]);

        var created = await _bank.CreateManualAsync(request);

        // Teacher-authored → approved immediately, source Manual, no document provenance.
        Assert.Equal(QuestionReviewStatus.Approved, created.ReviewStatus);
        Assert.Equal(QuestionSource.Manual, created.Source);
        Assert.Null(created.DocumentUploadId);
        Assert.Equal(3, created.Choices.Count);
        Assert.Single(created.Choices, c => c.IsCorrect);
        Assert.Equal("Inheritance", created.TopicName);
        Assert.Contains("OOP", created.Tags);
        Assert.Contains("C#", created.Tags);

        // Persisted with an embedding so it joins semantic search / dedup like an extracted question.
        var entity = await _db.Context.Questions.FirstAsync(q => q.Id == created.Id);
        Assert.Equal(_subject.Id, entity.SubjectId);
        Assert.NotNull(entity.Embedding);
        Assert.Equal(StubEmbeddingProvider.ModelName, entity.EmbeddingModel);

        // Immediately visible under the Approved filter.
        var approved = await _bank.SearchAsync(new QuestionSearchRequest(ReviewStatus: QuestionReviewStatus.Approved));
        Assert.Contains(approved.Items, q => q.Id == created.Id);
    }

    [Fact]
    public async Task CreateManual_TrueFalse_NormalizesAnswerAndKeepsNoChoices()
    {
        var request = new CreateQuestionRequest(
            _subject.Id, "A struct is a reference type.", BankQuestionType.TrueFalse,
            QuestionDifficulty.Easy, Marks: 1, CorrectAnswer: "False", Explanation: null,
            EstimatedTimeSeconds: null, BloomLevel: null, GradeLevel: null, TopicName: null,
            Tags: [], Choices: []);

        var created = await _bank.CreateManualAsync(request);

        Assert.Equal("false", created.CorrectAnswer);
        Assert.Empty(created.Choices);
    }

    [Fact]
    public async Task CreateManual_InvalidMcq_Throws()
    {
        // MCQ with no correct option marked is rejected by validation.
        var request = new CreateQuestionRequest(
            _subject.Id, "Pick one.", BankQuestionType.Mcq, QuestionDifficulty.Medium,
            Marks: 1, CorrectAnswer: null, Explanation: null, EstimatedTimeSeconds: null,
            BloomLevel: null, GradeLevel: null, TopicName: null, Tags: [],
            Choices: [new CreateQuestionChoiceDto("a", false), new CreateQuestionChoiceDto("b", false)]);

        await Assert.ThrowsAsync<ValidationException>(() => _bank.CreateManualAsync(request));
        Assert.Equal(0, await _db.Context.Questions.CountAsync());
    }

    [Fact]
    public async Task CreateManual_UnknownSubject_Throws()
    {
        var request = new CreateQuestionRequest(
            Guid.NewGuid(), "Orphan question.", BankQuestionType.ShortAnswer, QuestionDifficulty.Easy,
            Marks: 1, CorrectAnswer: "answer", Explanation: null, EstimatedTimeSeconds: null,
            BloomLevel: null, GradeLevel: null, TopicName: null, Tags: [], Choices: []);

        await Assert.ThrowsAsync<NotFoundException>(() => _bank.CreateManualAsync(request));
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, recursive: true);
    }
}
