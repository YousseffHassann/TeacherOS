using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Lessons;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Storage;
using Xunit;

namespace TeacherOS.UnitTests;

public class LessonPosterServiceTests : IDisposable
{
    private static readonly byte[] PngBytes = CenterBrandingServiceTests.PngBytes;
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly Lesson _lesson;
    private readonly FakeFileStorage _storage = new();
    private readonly FakeStreamTokenService _tokens = new();
    private readonly LessonPosterService _service;

    public LessonPosterServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _lesson = new Lesson { TenantId = _tenantId, CourseId = Guid.NewGuid(), Title = "Newton's laws", IsPublished = true };
        _db.Context.Lessons.Add(_lesson);
        _db.Context.SaveChanges();

        _service = new LessonPosterService(
            _db.Repo<Lesson>(), _storage, _tokens, TestImageUrls.Create(_tokens), _db.UnitOfWork);
    }

    [Fact]
    public async Task Upload_StoresFile_AndReturnsSignedImgUrl()
    {
        var dto = await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "Cover.PNG"));

        Assert.True(dto.HasPoster);
        Assert.StartsWith($"/api/v1/lessons/{_lesson.Id}/poster?token=tok-{_lesson.Id:N}&v=", dto.PosterUrl);

        var stored = Assert.Single(_storage.Files);
        Assert.StartsWith("lesson-posters/", stored.Key);
        Assert.EndsWith(".png", stored.Key);
        Assert.Equal(stored.Key, _lesson.PosterStoragePath);
        Assert.Equal("image/png", _lesson.PosterContentType);
    }

    [Fact]
    public async Task Upload_ReplacesPrevious_DeletesOldFile_AndChangesTheUrlVersion()
    {
        var first = await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "old.png"));
        var oldPath = _lesson.PosterStoragePath!;

        var second = await _service.UploadAsync(_lesson.Id, Upload(JpegBytes, "new.jpg"));

        Assert.Contains(oldPath, _storage.Deleted);
        Assert.Single(_storage.Files);
        Assert.Equal("image/jpeg", _lesson.PosterContentType);
        // Same lesson, same token — only the version tag differs, so browsers refetch.
        Assert.NotEqual(first.PosterUrl, second.PosterUrl);
    }

    [Theory]
    [InlineData("cover.svg")]
    [InlineData("cover.gif")]
    [InlineData("cover")]
    public async Task Upload_RejectsDisallowedTypes(string fileName)
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(_lesson.Id, Upload(PngBytes, fileName)));
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task Upload_RejectsBytesThatAreNotTheDeclaredImage()
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(_lesson.Id, Upload(JpegBytes, "fake.png")));

        Assert.Empty(_storage.Files);
        Assert.Null(_lesson.PosterStoragePath);
    }

    [Fact]
    public async Task Upload_RejectsEmptyAndOversizeFiles()
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(_lesson.Id, Upload([], "empty.png")));

        var big = new byte[LessonPosterService.MaxPosterBytes + 1];
        PngBytes.CopyTo(big, 0);
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(_lesson.Id, Upload(big, "big.png")));

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task Upload_ForAnotherCentersLesson_IsNotFound()
    {
        var foreign = new Lesson { TenantId = Guid.NewGuid(), CourseId = Guid.NewGuid(), Title = "Not ours" };
        _db.Context.Lessons.Add(foreign);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.UploadAsync(foreign.Id, Upload(PngBytes, "x.png")));
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task Remove_ClearsRow_AndDeletesFile()
    {
        await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "cover.png"));
        var path = _lesson.PosterStoragePath!;

        var dto = await _service.RemoveAsync(_lesson.Id);

        Assert.False(dto.HasPoster);
        Assert.Null(dto.PosterUrl);
        Assert.Null(_lesson.PosterStoragePath);
        Assert.Null(_lesson.PosterContentType);
        Assert.Contains(path, _storage.Deleted);
    }

    [Fact]
    public async Task Open_WithValidToken_ServesTheStoredFile()
    {
        await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "cover.png"));

        var stream = await _service.OpenAsync(_lesson.Id, $"tok-{_lesson.Id:N}");

        Assert.Equal("image/png", stream.ContentType);
        Assert.EndsWith(_lesson.PosterStoragePath!, stream.PhysicalPath);
    }

    [Fact]
    public async Task Open_WithWrongToken_IsRejected()
    {
        await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "cover.png"));

        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _service.OpenAsync(_lesson.Id, $"tok-{Guid.NewGuid():N}"));
    }

    [Fact]
    public async Task Open_WithoutPoster_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _service.OpenAsync(_lesson.Id, $"tok-{_lesson.Id:N}"));
    }

    [Fact]
    public async Task Open_OfSoftDeletedLesson_IsNotFound()
    {
        await _service.UploadAsync(_lesson.Id, Upload(PngBytes, "cover.png"));
        _lesson.IsDeleted = true;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.OpenAsync(_lesson.Id, $"tok-{_lesson.Id:N}"));
    }

    // --- Signed image URLs: stable within a day, fresh after a replacement ---

    [Theory]
    [InlineData("2026-07-05T00:00:00Z")]
    [InlineData("2026-07-05T12:00:00Z")]
    [InlineData("2026-07-05T23:59:59Z")]
    public void SignedUrl_TokenExpiry_IsTheSameDayBoundaryForTheWholeDay(string nowIso)
    {
        var now = DateTime.Parse(nowIso, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        var expiry = SignedImageUrls.ExpiryFrom(now);

        Assert.Equal(new DateTime(2026, 7, 7, 0, 0, 0, DateTimeKind.Utc), expiry);
        Assert.InRange((expiry - now).TotalHours, 24, 48);
    }

    [Fact]
    public void SignedUrl_WithRealHmacTokens_IsByteIdenticalWithinADay_AndRotatesAtMidnight()
    {
        var jwt = new JwtOptions { Issuer = "t", Audience = "t", SigningKey = "unit-test-signing-key-0123456789abcdef0123456789abcdef" };
        var clock = new FakeClock { UtcNow = new DateTime(2026, 7, 5, 9, 0, 0, DateTimeKind.Utc) };
        var hmac = new HmacStreamTokenService(Options.Create(jwt), clock);
        var user = new FakeCurrentUser();
        var urls = new SignedImageUrls(hmac, user, clock);
        var lessonId = Guid.NewGuid();

        var morning = urls.LessonPoster(lessonId, "lesson-posters/a.png");
        clock.UtcNow = clock.UtcNow.AddHours(9).AddTicks(1234); // same day, later, off-tick
        var evening = urls.LessonPoster(lessonId, "lesson-posters/a.png");
        clock.UtcNow = new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc);
        var nextDay = urls.LessonPoster(lessonId, "lesson-posters/a.png");

        Assert.Equal(morning, evening); // the browser cache can hit all day
        Assert.NotEqual(morning, nextDay);

        // And the token embedded in the URL is a real, valid grant for that lesson.
        var token = Uri.UnescapeDataString(morning!.Split("token=")[1].Split('&')[0]);
        Assert.True(hmac.Validate(token, lessonId).IsValid);
        Assert.False(hmac.Validate(token, Guid.NewGuid()).IsValid);
    }

    [Fact]
    public void SignedUrl_VersionTag_FollowsTheStoredPath_NotTheClock()
    {
        var lessonId = Guid.NewGuid();
        var urls = TestImageUrls.Create();

        var a1 = urls.LessonPoster(lessonId, "lesson-posters/a.png");
        var a2 = urls.LessonPoster(lessonId, "lesson-posters/a.png");
        var b = urls.LessonPoster(lessonId, "lesson-posters/b.png");

        Assert.Equal(a1, a2);
        Assert.NotEqual(a1, b);
        Assert.DoesNotContain("lesson-posters", a1); // the path itself never leaks
        Assert.Null(urls.LessonPoster(lessonId, null));
    }

    private static FileUpload Upload(byte[] bytes, string fileName) =>
        new(new MemoryStream(bytes), fileName, "application/octet-stream", bytes.Length);

    public void Dispose() => _db.Dispose();
}
