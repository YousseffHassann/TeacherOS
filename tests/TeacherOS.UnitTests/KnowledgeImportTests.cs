using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Knowledge;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Knowledge;
using TeacherOS.Domain.Lessons;
using TeacherOS.Infrastructure.Storage;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

internal sealed class FakeTextExtractor : IDocumentTextExtractor
{
    public Task<string> ExtractTextAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default) =>
        Task.FromResult("extracted text");
}

public class KnowledgeImportTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"teacheros-test-{Guid.NewGuid():N}");
    private readonly LocalFileStorage _storage;
    private readonly KnowledgeBaseService _service;
    private readonly Course _course;
    private readonly Lesson _lesson;

    public KnowledgeImportTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _storage = new LocalFileStorage(Options.Create(new StorageOptions { RootPath = _root }));
        _course = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Physics" };
        _lesson = new Lesson { TenantId = _tenantId, CourseId = _course.Id, Title = "L1" };
        _db.Context.AddRange(_course, _lesson);
        _db.Context.SaveChanges();

        _service = new KnowledgeBaseService(
            _db.Repo<KnowledgeDocument>(), _db.Repo<KnowledgeChunk>(), _db.Repo<Course>(),
            _db.Repo<LessonResource>(), _storage, new FakeTextExtractor(),
            new FakeEmbeddingProvider(), _db.UnitOfWork,
            new FakeCurrentUser { TenantId = _tenantId });
    }

    private LessonResource AddResource(string fileName, LessonResourceType type)
    {
        using var content = new MemoryStream("file-bytes"u8.ToArray());
        var stored = _storage.SaveAsync("lesson-resources", Path.GetExtension(fileName), content).Result;
        var resource = new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = type,
            FileName = fileName, StoredPath = stored,
        };
        _db.Context.Add(resource);
        _db.Context.SaveChanges();
        return resource;
    }

    [Fact]
    public async Task Import_CopiesSupportedFiles_SkipsVideosAndLinks()
    {
        AddResource("notes.pdf", LessonResourceType.Pdf);
        AddResource("sheet.docx", LessonResourceType.Document);
        AddResource("clip.mp4", LessonResourceType.Video);
        _db.Context.Add(new LessonResource
        {
            TenantId = _tenantId, LessonId = _lesson.Id, ResourceType = LessonResourceType.Link,
            FileName = "youtube", ExternalUrl = "https://youtu.be/x",
        });
        _db.Context.SaveChanges();

        var result = await _service.ImportFromLessonsAsync(_course.Id);

        Assert.Equal(2, result.Imported);
        Assert.Equal(1, result.Skipped); // mp4 (the link has no StoredPath and never matches)
        var docs = _db.Context.Set<KnowledgeDocument>().ToList();
        Assert.Equal(2, docs.Count);
        Assert.All(docs, d => Assert.NotNull(d.SourceLessonResourceId));
        // The knowledge copy is a NEW blob, not the lesson's own path.
        var lessonPaths = _db.Context.Set<LessonResource>().Select(r => r.StoredPath).ToHashSet();
        Assert.All(docs, d => Assert.DoesNotContain(d.StoragePath, lessonPaths));
    }

    [Fact]
    public async Task Import_IsIdempotent()
    {
        AddResource("notes.pdf", LessonResourceType.Pdf);

        var first = await _service.ImportFromLessonsAsync(_course.Id);
        var second = await _service.ImportFromLessonsAsync(_course.Id);

        Assert.Equal(1, first.Imported);
        Assert.Equal(0, second.Imported);
        Assert.Equal(1, second.Skipped);
        Assert.Single(_db.Context.Set<KnowledgeDocument>().ToList());
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
