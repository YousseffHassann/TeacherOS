using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

/// <summary>A lesson's cover state after an upload or removal.</summary>
public sealed record LessonPosterDto(Guid LessonId, bool HasPoster, string? PosterUrl);

public interface ILessonPosterService
{
    /// <summary>Stores a new poster (PNG/JPG/WebP, up to 3 MB) and discards the previous file.</summary>
    Task<LessonPosterDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default);

    Task<LessonPosterDto> RemoveAsync(Guid lessonId, CancellationToken ct = default);

    /// <summary>Resolves a poster request authorized by its signed token (no JWT on image requests).</summary>
    Task<ResourceStream> OpenAsync(Guid lessonId, string token, CancellationToken ct = default);
}

/// <summary>
/// The optional cover image of a lesson. Same trust model as the center logo: the extension
/// picks the content type, the magic bytes must agree, the file lives in private storage under
/// a random name, and the SPA reaches it only through a signed per-user URL
/// (<see cref="ISignedImageUrls"/>). Posters are deliberately NOT gated like lesson resources:
/// a locked or unpaid lesson still shows its (blurred) cover on the student's list — teasing
/// what comes next is the whole point of a poster.
/// </summary>
public sealed class LessonPosterService(
    IRepository<Lesson> lessons,
    IFileStorage fileStorage,
    IStreamTokenService streamTokens,
    ISignedImageUrls imageUrls,
    IUnitOfWork unitOfWork) : ILessonPosterService
{
    public const long MaxPosterBytes = 3 * 1024 * 1024;
    private const string StorageCategory = "lesson-posters";

    /// <summary>Allowed poster types with their trusted content types. SVG is excluded for the
    /// same reason as logos: it can carry script.</summary>
    private static readonly Dictionary<string, string> PosterContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
        };

    public async Task<LessonPosterDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !PosterContentTypes.TryGetValue(extension, out var contentType))
            throw new ConflictException(ValidationMessages.L(
                "The poster must be a PNG, JPG or WebP image.",
                "يجب أن يكون البوستر صورة PNG أو JPG أو WebP."));
        if (upload.Length <= 0 || upload.Length > MaxPosterBytes)
            throw TooLargeOrEmpty();

        // Buffer first: the signature is checked before a single byte reaches storage, and the
        // declared length is never trusted over what was actually sent.
        using var buffer = new MemoryStream();
        await upload.Content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0 || buffer.Length > MaxPosterBytes)
            throw TooLargeOrEmpty();
        if (!ImageSignature.Matches(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), contentType))
            throw new ConflictException(ValidationMessages.L(
                "The file is not a valid image.", "الملف ليس صورة صالحة."));

        buffer.Position = 0;
        var storedPath = await fileStorage.SaveAsync(StorageCategory, extension, buffer, ct);
        var previous = lesson.PosterStoragePath;
        lesson.PosterStoragePath = storedPath;
        lesson.PosterContentType = contentType;
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            // The new file is on disk but no row references it; drop it so a failed save never
            // leaks storage — and the previous poster stays untouched.
            fileStorage.Delete(storedPath);
            throw;
        }

        // Only once the replacement is committed: a failed save must not leave the lesson bare.
        if (previous is not null)
            fileStorage.Delete(previous);

        return ToDto(lesson);
    }

    public async Task<LessonPosterDto> RemoveAsync(Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
        var previous = lesson.PosterStoragePath;
        lesson.PosterStoragePath = null;
        lesson.PosterContentType = null;
        await unitOfWork.SaveChangesAsync(ct);

        if (previous is not null)
            fileStorage.Delete(previous);

        return ToDto(lesson);
    }

    public async Task<ResourceStream> OpenAsync(Guid lessonId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, lessonId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Image token is invalid.");

        // The token is the authorization here (image elements carry no JWT, hence no tenant
        // claim), so the lookup ignores the tenant filter — and re-applies soft delete by hand.
        var poster = await lessons.Query().IgnoreQueryFilters()
            .Where(l => l.Id == lessonId && !l.IsDeleted)
            .Select(l => new { l.PosterStoragePath, l.PosterContentType })
            .FirstOrDefaultAsync(ct);
        if (poster?.PosterStoragePath is null || !fileStorage.Exists(poster.PosterStoragePath))
            throw new NotFoundException(nameof(Lesson), lessonId);

        return new ResourceStream(
            fileStorage.GetPhysicalPath(poster.PosterStoragePath),
            poster.PosterContentType ?? "image/jpeg",
            "poster");
    }

    private static ConflictException TooLargeOrEmpty() => new(ValidationMessages.L(
        "The poster is empty or exceeds the 3 MB limit.",
        "البوستر فارغ أو يتجاوز الحد الأقصى 3 ميجابايت."));

    private LessonPosterDto ToDto(Lesson lesson) => new(
        lesson.Id,
        lesson.PosterStoragePath is not null,
        imageUrls.LessonPoster(lesson.Id, lesson.PosterStoragePath));
}
