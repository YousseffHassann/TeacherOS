using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public interface ILessonResourceService
{
    Task<LessonResourceDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default);
    Task<LessonResourceDto> AddLinkAsync(Guid lessonId, AddLinkResourceRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid lessonId, Guid resourceId, CancellationToken ct = default);

    /// <summary>Staff: sets (or clears) the per-student viewing budget of a video.</summary>
    Task<LessonResourceDto> SetViewLimitAsync(Guid lessonId, Guid resourceId, SetViewLimitRequest request, CancellationToken ct = default);

    /// <summary>Issues a short-lived, user-bound playback grant after authorization checks.</summary>
    Task<ResourceAccessDto> GrantAccessAsync(Guid resourceId, CancellationToken ct = default);

    /// <summary>Resolves a stream request authorized by a token (no JWT on media requests).</summary>
    Task<ResourceStream> OpenStreamAsync(Guid resourceId, string token, CancellationToken ct = default);
}

/// <summary>A file on local disk at <paramref name="PhysicalPath"/> — unless the file is in
/// object storage (the path is then empty): with <paramref name="RedirectUrl"/> set the caller
/// redirects to that signed URL; with <paramref name="ObjectKey"/> set it relays the object's
/// bytes itself, because the provider cannot sign URLs.</summary>
public sealed record ResourceStream(
    string PhysicalPath, string ContentType, string FileName, string? RedirectUrl = null, string? ObjectKey = null);

/// <summary>
/// Content-protection rules, all enforced server-side:
/// 1. Files live outside every public URL space; only this service reads them.
/// 2. Playback needs a grant: teachers get one inside their tenant; students only for
///    published lessons of groups they are actively enrolled in.
/// 3. Grants are HMAC tokens bound to (resource, user) and expire in minutes, so a
///    shared or scraped URL stops working almost immediately.
/// 4. Videos are streamed with range support and no download disposition — there is no
///    "download" endpoint for protected media at all.
/// 5. A saved live-lesson recording lives at the streaming provider instead of on disk. It
///    goes through the same grant (so every rule above still applies) and plays from a
///    provider URL signed for the same lifetime.
/// 6. An uploaded video goes to object storage (R2, else TeraBox) when one is configured.
///    The stream endpoint still checks the grant token, then redirects to an R2 URL signed
///    for the grant lifetime, or relays TeraBox's bytes itself — neither has a public address.
/// </summary>
public sealed class LessonResourceService(
    IRepository<Lesson> lessons,
    IRepository<LessonResource> resources,
    IUnitOfWork unitOfWork,
    IFileStorage fileStorage,
    IObjectStorage objectStorage,
    IDocumentPdfConverter pdfConverter,
    IStreamTokenService streamTokens,
    ICurrentUser currentUser,
    ILessonAccessService lessonAccess,
    ILessonWatchService lessonWatches,
    ILiveStreamGateway liveStream,
    Microsoft.Extensions.Options.IOptions<AppOptions> appOptions,
    ILogger<LessonResourceService> logger) : ILessonResourceService
{
    /// <summary>The provider refuses playback tokens that outlive this.</summary>
    private static readonly TimeSpan MaxProviderGrant = TimeSpan.FromHours(23);

    // Configurable (App:LessonGrantHours, default 24h) so materials stay accessible
    // across a study day. Every grant re-checks enrollment, active status and payment,
    // so a longer link never widens who may access — only how long one opened link lasts.
    private TimeSpan GrantLifetime => TimeSpan.FromHours(Math.Max(1, appOptions.Value.LessonGrantHours));
    public const long MaxUploadBytes = 3L * 1024 * 1024 * 1024;

    /// <summary>Allowed upload types; anything else is rejected before touching disk.</summary>
    private static readonly Dictionary<string, (LessonResourceType Type, string ContentType)> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".mp4"] = (LessonResourceType.Video, "video/mp4"),
            [".webm"] = (LessonResourceType.Video, "video/webm"),
            [".pdf"] = (LessonResourceType.Pdf, "application/pdf"),
            [".png"] = (LessonResourceType.Image, "image/png"),
            [".jpg"] = (LessonResourceType.Image, "image/jpeg"),
            [".jpeg"] = (LessonResourceType.Image, "image/jpeg"),
            [".doc"] = (LessonResourceType.Document, "application/msword"),
            [".docx"] = (LessonResourceType.Document, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            [".ppt"] = (LessonResourceType.Document, "application/vnd.ms-powerpoint"),
            [".pptx"] = (LessonResourceType.Document, "application/vnd.openxmlformats-officedocument.presentationml.presentation")
        };

    public async Task<LessonResourceDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedExtensions.TryGetValue(extension, out var known))
            throw new ConflictException($"File type '{extension}' is not allowed.");
        if (upload.Length <= 0 || upload.Length > MaxUploadBytes)
            throw new ConflictException(ValidationMessages.L("File is empty or exceeds the 3 GB limit.", "الملف فارغ أو يتجاوز الحد الأقصى 3 جيجابايت."));

        // Videos are the only files big enough to exhaust the web host's disk and bandwidth,
        // so they alone go to object storage; everything else stays on local disk.
        string? storedPath = null, objectKey = null;
        if (known.Type == LessonResourceType.Video && objectStorage.IsConfigured)
            objectKey = await objectStorage.SaveAsync("lessons", extension, upload.Content, upload.Length, known.ContentType, ct);
        else
            storedPath = await fileStorage.SaveAsync("lessons", extension, upload.Content, ct);

        // Office documents can't be shown inline by a browser, so render a PDF alongside the
        // original and serve that in the pdf.js viewer. Conversion is best-effort: if it is
        // unavailable or fails, the upload still succeeds with only the original stored.
        var pdfStoredPath = storedPath is null ? null : await TryRenderPdfAsync(known.Type, extension, storedPath, ct);

        var resource = new LessonResource
        {
            TenantId = lesson.TenantId,
            LessonId = lesson.Id,
            ResourceType = known.Type,
            FileName = Path.GetFileName(upload.FileName),
            StoredPath = storedPath,
            ObjectStorageKey = objectKey,
            PdfStoredPath = pdfStoredPath,
            ContentType = known.ContentType, // trusted mapping, not the client's header
            FileSizeBytes = upload.Length,
            SortOrder = await NextSortOrderAsync(lesson.Id, ct)
        };
        try
        {
            await resources.AddAsync(resource, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            // Files are already stored but no row will reference them; delete them so a failed
            // or cancelled save never leaks storage (closes the original-file case too).
            if (pdfStoredPath is not null) fileStorage.Delete(pdfStoredPath);
            if (storedPath is not null) fileStorage.Delete(storedPath);
            if (objectKey is not null) await TryDeleteObjectAsync(objectKey);
            throw;
        }
        return ToDto(resource);
    }

    public async Task<LessonResourceDto> AddLinkAsync(Guid lessonId, AddLinkResourceRequest request, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ConflictException(ValidationMessages.L("The link must be a valid http(s) URL.", "يجب أن يكون الرابط عنوان http(s) صالحًا."));

        var resource = new LessonResource
        {
            TenantId = lesson.TenantId,
            LessonId = lesson.Id,
            ResourceType = LessonResourceType.Link,
            FileName = request.Title.Trim(),
            ExternalUrl = uri.ToString(),
            SortOrder = await NextSortOrderAsync(lesson.Id, ct)
        };
        await resources.AddAsync(resource, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(resource);
    }

    public async Task DeleteAsync(Guid lessonId, Guid resourceId, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .FirstOrDefaultAsync(r => r.Id == resourceId && r.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        if (resource.StoredPath is not null)
            fileStorage.Delete(resource.StoredPath);
        if (resource.PdfStoredPath is not null)
            fileStorage.Delete(resource.PdfStoredPath);
        resources.Remove(resource);
        await unitOfWork.SaveChangesAsync(ct);

        // An object left in the bucket is billed for as long as it exists; like the recording
        // below, a failure here only leaves an orphan to clean up by hand.
        if (resource.ObjectStorageKey is { } objectKey)
            await TryDeleteObjectAsync(objectKey);

        // A recording kept at the provider is billed for as long as it exists there. The row
        // is already gone, so a failure here only leaves an orphan to clean up by hand.
        if (resource.StreamVideoId is { } videoId)
        {
            try
            {
                await liveStream.DeleteVideoAsync(videoId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not delete recording {VideoId} at the streaming provider; it still occupies storage there.", videoId);
            }
        }
    }

    /// <summary>Best-effort: the caller has already committed (or is already failing).</summary>
    private async Task TryDeleteObjectAsync(string key)
    {
        try
        {
            await objectStorage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not delete object {Key} from object storage; it still occupies storage there.", key);
        }
    }

    /// <summary>Renders an Office document to PDF for viewing; returns null when not applicable or on failure.</summary>
    private async Task<string?> TryRenderPdfAsync(LessonResourceType type, string extension, string storedPath, CancellationToken ct)
    {
        if (type != LessonResourceType.Document || !pdfConverter.CanConvert(extension))
            return null;

        await using var source = fileStorage.OpenRead(storedPath);
        await using var pdf = await pdfConverter.ConvertToPdfAsync(source, extension, ct);
        return pdf is null ? null : await fileStorage.SaveAsync("lessons", ".pdf", pdf, ct);
    }

    public async Task<ResourceAccessDto> GrantAccessAsync(Guid resourceId, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .Include(r => r.Lesson).ThenInclude(l => l!.Sessions)
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var student = await lessonAccess.EnsureCanViewAsync(resource.Lesson!, ct);

        // Limited videos: opening one costs a viewing sitting (students only) — the check
        // sits on the grant because that is the only door to the stream.
        if (student is not null && resource.ResourceType == LessonResourceType.Video)
            await lessonWatches.RegisterViewAsync(resource, student.Id, ct);

        if (resource.StreamVideoId is { } videoId)
        {
            var lifetime = GrantLifetime < MaxProviderGrant ? GrantLifetime : MaxProviderGrant;
            return new ResourceAccessDto(
                resource.Id,
                resource.ResourceType,
                liveStream.CreatePlaybackUrl(videoId, lifetime),
                (int)lifetime.TotalSeconds,
                Hls: true);
        }

        var token = streamTokens.Issue(resource.Id, userId, GrantLifetime);
        return new ResourceAccessDto(
            resource.Id,
            resource.ResourceType,
            $"/api/v1/lessons/resources/{resource.Id}/stream?token={Uri.EscapeDataString(token)}",
            (int)GrantLifetime.TotalSeconds);
    }

    public async Task<ResourceStream> OpenStreamAsync(Guid resourceId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, resourceId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Stream token is invalid.");

        // The token is the authorization here (media elements can't send JWTs), so the
        // lookup must ignore the per-request tenant filter and check the stored file only.
        var resource = await resources.Query().IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        if (resource.ObjectStorageKey is { } objectKey)
        {
            if (!objectStorage.CanRead(objectKey))
                throw new NotFoundException(nameof(LessonResource), resourceId);
            var objectContentType = resource.ContentType ?? "application/octet-stream";
            return objectStorage.CreateReadUrl(objectKey, GrantLifetime) is { } signedUrl
                ? new ResourceStream(string.Empty, objectContentType, resource.FileName, RedirectUrl: signedUrl)
                : new ResourceStream(string.Empty, objectContentType, resource.FileName, ObjectKey: objectKey);
        }

        // Office documents are streamed as their rendered PDF so the pdf.js viewer can show
        // them; everything else streams the original bytes.
        var servePdf = resource.ResourceType == LessonResourceType.Document && resource.PdfStoredPath is not null;
        var streamPath = servePdf ? resource.PdfStoredPath : resource.StoredPath;
        var contentType = servePdf ? "application/pdf" : resource.ContentType ?? "application/octet-stream";

        if (streamPath is null || !fileStorage.Exists(streamPath))
            throw new NotFoundException(nameof(LessonResource), resourceId);

        return new ResourceStream(
            fileStorage.GetPhysicalPath(streamPath),
            contentType,
            resource.FileName);
    }

    public async Task<LessonResourceDto> SetViewLimitAsync(
        Guid lessonId, Guid resourceId, SetViewLimitRequest request, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .FirstOrDefaultAsync(r => r.Id == resourceId && r.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);
        if (resource.ResourceType != LessonResourceType.Video)
            throw new ConflictException(ValidationMessages.L(
                "View limits apply to videos only.", "حد المشاهدات يخص الفيديوهات فقط."));
        if (request.MaxViews is { } limit && limit is < 1 or > 100)
            throw new ConflictException(ValidationMessages.L(
                "The view limit must be between 1 and 100 (or empty for unlimited).",
                "يجب أن يكون حد المشاهدات بين 1 و100 (أو فارغًا لغير محدود)."));

        resource.MaxViews = request.MaxViews;
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(resource);
    }

    private async Task<int> NextSortOrderAsync(Guid lessonId, CancellationToken ct)
    {
        var max = await resources.Query()
            .Where(r => r.LessonId == lessonId)
            .Select(r => (int?)r.SortOrder)
            .MaxAsync(ct);
        return (max ?? 0) + 1;
    }

    private static LessonResourceDto ToDto(LessonResource r) => new(
        r.Id, r.ResourceType, r.FileName, r.ContentType, r.FileSizeBytes, r.ExternalUrl, r.SortOrder,
        PdfPreview: r.PdfStoredPath is not null, MaxViews: r.MaxViews);
}
