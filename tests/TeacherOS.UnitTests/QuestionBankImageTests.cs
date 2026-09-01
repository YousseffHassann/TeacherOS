using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class QuestionBankImageTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Subject _subject;
    private readonly Question _question;
    private readonly FakeFileStorage _storage = new();
    private readonly FakeStreamTokenService _tokens = new();
    private readonly QuestionBankService _bank;

    public QuestionBankImageTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _subject = new Subject { TenantId = _tenantId, Name = "Geometry" };
        _db.Context.Subjects.Add(_subject);
        _db.Context.SaveChanges();

        _question = new Question { TenantId = _tenantId, SubjectId = _subject.Id, QuestionText = "What does the figure show?" };
        _db.Context.Questions.Add(_question);
        _db.Context.SaveChanges();

        var currentUser = new FakeCurrentUser { TenantId = _tenantId };
        var semantic = new QuestionSemanticService(new StubEmbeddingProvider(), _db.Repo<Question>());
        _bank = new QuestionBankService(
            _db.Repo<Question>(), _db.Repo<QuestionImage>(), _db.Repo<Topic>(), _db.Repo<Tag>(),
            _db.Repo<DocumentUpload>(), _db.Repo<Subject>(), _storage, _tokens,
            new QuestionImageFileCleaner(
                _db.Repo<QuestionImage>(), _db.Repo<TeacherOS.Domain.Assessments.ExamQuestionImage>(), _storage),
            _db.UnitOfWork, currentUser, new CreateQuestionRequestValidator(), semantic,
            Options.Create(new AppOptions()), NullLogger<QuestionBankService>.Instance);
    }

    private static FileUpload Upload(string fileName = "figure.png", long? length = null, int bytes = 128) =>
        new(new MemoryStream(new byte[bytes]), fileName, "image/png", length ?? bytes);

    [Fact]
    public async Task AddImage_StoresFileAndRow_ReturnsTokenedUrl()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload(), "  The triangle  ");

        Assert.Equal("The triangle", dto.Caption); // trimmed
        Assert.Equal(1, dto.DisplayOrder);
        Assert.Equal(
            $"/api/v1/questions/images/{dto.Id}/stream?token={FakeStreamTokenService.TokenFor(dto.Id)}",
            dto.Url);

        var row = await _db.Context.QuestionImages.SingleAsync();
        Assert.Equal(dto.Id, row.Id);
        Assert.Equal(_question.Id, row.QuestionId);
        Assert.StartsWith("question-images/", row.StoragePath);
        Assert.EndsWith(".png", row.StoragePath);
        Assert.True(_storage.Exists(row.StoragePath));
    }

    [Fact]
    public async Task AddImage_AppendsDisplayOrder_AndShowsUpInDetailAndSearch()
    {
        var first = await _bank.AddImageAsync(_question.Id, Upload(), null);
        var second = await _bank.AddImageAsync(_question.Id, Upload("b.jpg"), "second");

        Assert.Equal(1, first.DisplayOrder);
        Assert.Equal(2, second.DisplayOrder);

        var detail = await _bank.GetAsync(_question.Id);
        Assert.Equal(new[] { first.Id, second.Id }, detail.Images.Select(i => i.Id).ToArray());
        Assert.All(detail.Images, i => Assert.StartsWith($"/api/v1/questions/images/{i.Id}/stream?token=", i.Url));

        var search = await _bank.SearchAsync(new QuestionSearchRequest());
        Assert.Equal(2, search.Items.Single(s => s.Id == _question.Id).ImageCount);
    }

    [Fact]
    public async Task AddImage_DisallowedExtension_Throws_NothingStored()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _bank.AddImageAsync(_question.Id, Upload("payload.svg"), null));

        Assert.Empty(_storage.Files);
        Assert.Equal(0, await _db.Context.QuestionImages.CountAsync());
    }

    [Fact]
    public async Task AddImage_EmptyOrOversizedFile_Throws()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _bank.AddImageAsync(_question.Id, Upload(length: 0), null));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _bank.AddImageAsync(_question.Id, Upload(length: 5 * 1024 * 1024 + 1), null));

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task AddImage_CaptionOver500Chars_Throws()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _bank.AddImageAsync(_question.Id, Upload(), new string('a', 501)));

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task AddImage_CapsAtFourImagesPerQuestion()
    {
        for (var i = 0; i < 4; i++)
            await _bank.AddImageAsync(_question.Id, Upload($"f{i}.png"), null);

        await Assert.ThrowsAsync<ConflictException>(() =>
            _bank.AddImageAsync(_question.Id, Upload("one-too-many.png"), null));

        Assert.Equal(4, await _db.Context.QuestionImages.CountAsync());
        Assert.Equal(4, _storage.Files.Count);
    }

    [Fact]
    public async Task AddImage_UnknownOrForeignTenantQuestion_Throws()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _bank.AddImageAsync(Guid.NewGuid(), Upload(), null));

        // A question of another tenant is invisible through the tenant filter.
        var foreign = new Question { TenantId = Guid.NewGuid(), SubjectId = _subject.Id, QuestionText = "Foreign" };
        _db.Context.Questions.Add(foreign);
        await _db.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _bank.AddImageAsync(foreign.Id, Upload(), null));
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task RemoveImage_DeletesRow_AndUnreferencedFile()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload(), null);
        var path = (await _db.Context.QuestionImages.SingleAsync()).StoragePath;

        await _bank.RemoveImageAsync(_question.Id, dto.Id);

        Assert.Equal(0, await _db.Context.QuestionImages.CountAsync());
        Assert.False(_storage.Exists(path));
        Assert.Contains(path, _storage.Deleted);
    }

    [Fact]
    public async Task RemoveImage_SharedFile_IsKeptUntilLastReferenceGoes()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload(), null);
        var path = (await _db.Context.QuestionImages.SingleAsync()).StoragePath;

        // Extraction can attach the same stored file to a second question: rows are
        // copies, the file is shared, so deletion must be ref-counted by StoragePath.
        var other = new Question { TenantId = _tenantId, SubjectId = _subject.Id, QuestionText = "Shares the figure" };
        other.Images.Add(new QuestionImage { StoragePath = path });
        _db.Context.Questions.Add(other);
        await _db.Context.SaveChangesAsync();

        await _bank.RemoveImageAsync(_question.Id, dto.Id);
        Assert.True(_storage.Exists(path)); // still referenced by the other question

        var remaining = await _db.Context.QuestionImages.SingleAsync();
        await _bank.RemoveImageAsync(other.Id, remaining.Id);
        Assert.False(_storage.Exists(path)); // last reference gone -> file deleted
    }

    [Fact]
    public async Task RemoveImage_UnknownImageOrWrongQuestion_Throws()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload(), null);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _bank.RemoveImageAsync(_question.Id, Guid.NewGuid()));

        var otherQuestion = new Question { TenantId = _tenantId, SubjectId = _subject.Id, QuestionText = "Other" };
        _db.Context.Questions.Add(otherQuestion);
        await _db.Context.SaveChangesAsync();

        // The image must be reached through ITS parent question.
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _bank.RemoveImageAsync(otherQuestion.Id, dto.Id));
        Assert.Equal(1, await _db.Context.QuestionImages.CountAsync());
    }

    [Fact]
    public async Task OpenImageStream_ValidToken_ResolvesTrustedContentType()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload("figure.jpeg"), null);

        var stream = await _bank.OpenImageStreamAsync(dto.Id, FakeStreamTokenService.TokenFor(dto.Id));

        Assert.Equal("image/jpeg", stream.ContentType); // from the stored extension, not the client
        Assert.Contains("question-images", stream.PhysicalPath);
    }

    [Fact]
    public async Task OpenImageStream_InvalidToken_IsRejected()
    {
        var dto = await _bank.AddImageAsync(_question.Id, Upload(), null);

        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _bank.OpenImageStreamAsync(dto.Id, "not-a-valid-token"));
    }

    public void Dispose() => _db.Dispose();
}
