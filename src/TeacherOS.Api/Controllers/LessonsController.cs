using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/lessons")]
[Authorize] // per-action roles below; GrantAccess is open to students (service checks enrollment)
public sealed class LessonsController(
    ILessonService lessonService,
    ILessonResourceService resourceService,
    ILessonPosterService posterService,
    ILessonCommentService commentService,
    ILessonWatchService watchService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    [HttpGet]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<PagedResult<LessonListItemDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? courseId = null,
        [FromQuery] Guid? groupId = null,
        [FromQuery] bool? published = null,
        CancellationToken ct = default) =>
        Ok(await lessonService.GetPagedAsync(page, pageSize, courseId, groupId, published, ct));

    [HttpGet("{lessonId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonDto>> GetById(Guid lessonId, CancellationToken ct) =>
        Ok(await lessonService.GetByIdAsync(lessonId, ct));

    [HttpPost]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonDto>> Create(CreateLessonRequest request, CancellationToken ct)
    {
        var lesson = await lessonService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { lessonId = lesson.Id }, lesson);
    }

    [HttpPut("{lessonId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonDto>> Update(Guid lessonId, UpdateLessonRequest request, CancellationToken ct) =>
        Ok(await lessonService.UpdateAsync(lessonId, request, ct));

    [HttpDelete("{lessonId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> Delete(Guid lessonId, CancellationToken ct)
    {
        await lessonService.DeleteAsync(lessonId, ct);
        return NoContent();
    }

    // --- Poster (cover image) ---

    /// <summary>Replaces the lesson's cover image (multipart: file). PNG, JPG or WebP up to 3 MB.</summary>
    [HttpPut("{lessonId:guid}/poster")]
    [Authorize(Roles = Staff)]
    [RequestSizeLimit(4_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 4_000_000)]
    public async Task<ActionResult<LessonPosterDto>> UploadPoster(Guid lessonId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await posterService.UploadAsync(lessonId, upload, ct));
    }

    [HttpDelete("{lessonId:guid}/poster")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonPosterDto>> RemovePoster(Guid lessonId, CancellationToken ct) =>
        Ok(await posterService.RemoveAsync(lessonId, ct));

    /// <summary>
    /// Serves the poster authorized by its signed token (img elements cannot send JWTs).
    /// Cacheable per user for a day — the URL changes whenever the poster is replaced.
    /// </summary>
    [HttpGet("{lessonId:guid}/poster")]
    [AllowAnonymous]
    public async Task<IActionResult> Poster(Guid lessonId, [FromQuery] string token, CancellationToken ct)
    {
        var image = await posterService.OpenAsync(lessonId, token, ct);
        Response.Headers.CacheControl = $"private, max-age={SignedImageUrls.CacheSeconds}";
        return PhysicalFile(image.PhysicalPath, image.ContentType);
    }

    // --- Protected resources ---

    /// <summary>Streams a file directly to private storage without multipart temporary-file buffering.</summary>
    [HttpPost("{lessonId:guid}/resources/file")]
    [Authorize(Roles = Staff)]
    [Consumes("application/octet-stream")]
    [RequestSizeLimit(LessonResourceService.MaxUploadBytes)]
    public async Task<ActionResult<LessonResourceDto>> UploadFile(
        Guid lessonId, [FromQuery] string fileName, CancellationToken ct)
    {
        if (Request.ContentLength is not { } length)
            return StatusCode(StatusCodes.Status411LengthRequired);
        if (length > LessonResourceService.MaxUploadBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge);

        var upload = new FileUpload(Request.Body, fileName, "application/octet-stream", length);
        return Ok(await resourceService.UploadAsync(lessonId, upload, ct));
    }

    /// <summary>Uploads a protected file (video/pdf/document/image) into private storage.</summary>
    [HttpPost("{lessonId:guid}/resources")]
    [Authorize(Roles = Staff)]
    [RequestSizeLimit(550_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 550_000_000)]
    public async Task<ActionResult<LessonResourceDto>> Upload(Guid lessonId, IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await resourceService.UploadAsync(lessonId, upload, ct));
    }

    [HttpPost("{lessonId:guid}/resources/link")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonResourceDto>> AddLink(Guid lessonId, AddLinkResourceRequest request, CancellationToken ct) =>
        Ok(await resourceService.AddLinkAsync(lessonId, request, ct));

    [HttpDelete("{lessonId:guid}/resources/{resourceId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> DeleteResource(Guid lessonId, Guid resourceId, CancellationToken ct)
    {
        await resourceService.DeleteAsync(lessonId, resourceId, ct);
        return NoContent();
    }

    /// <summary>
    /// Issues a short-lived, user-bound playback grant. This is the ONLY way to obtain a
    /// media URL; the URL expires in minutes and is useless to anyone it is shared with.
    /// </summary>
    [HttpPost("resources/{resourceId:guid}/access")]
    [Authorize] // students included; enrollment is checked in the service
    public async Task<ActionResult<ResourceAccessDto>> GrantAccess(Guid resourceId, CancellationToken ct) =>
        Ok(await resourceService.GrantAccessAsync(resourceId, ct));

    /// <summary>
    /// Records the caller's video playback progress (the intervals actually played).
    /// Students only — staff previews return null and are not tracked.
    /// </summary>
    [HttpPost("resources/{resourceId:guid}/watch")]
    [Authorize]
    public async Task<ActionResult<ResourceWatchDto?>> ReportWatch(
        Guid resourceId, ReportWatchProgressRequest request, CancellationToken ct) =>
        Ok(await watchService.ReportProgressAsync(resourceId, request, ct));

    /// <summary>Who watched (and how much of) each video of the lesson.</summary>
    [HttpGet("{lessonId:guid}/watch-report")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonWatchReportDto>> WatchReport(Guid lessonId, CancellationToken ct) =>
        Ok(await watchService.GetLessonReportAsync(lessonId, ct));

    /// <summary>Sets (or clears, with null) the per-student viewing budget of a video.</summary>
    [HttpPut("{lessonId:guid}/resources/{resourceId:guid}/view-limit")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonResourceDto>> SetViewLimit(
        Guid lessonId, Guid resourceId, SetViewLimitRequest request, CancellationToken ct) =>
        Ok(await resourceService.SetViewLimitAsync(lessonId, resourceId, request, ct));

    /// <summary>Gives one student their viewing budget back; watch progress is kept.</summary>
    [HttpPost("resources/{resourceId:guid}/watch/{studentId:guid}/reset-views")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> ResetViews(Guid resourceId, Guid studentId, CancellationToken ct)
    {
        await watchService.ResetViewsAsync(resourceId, studentId, ct);
        return NoContent();
    }

    /// <summary>Credits one student with having watched a video (e.g. watched before tracking, or in class).</summary>
    [HttpPost("resources/{resourceId:guid}/watch/{studentId:guid}/mark-watched")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> MarkWatched(Guid resourceId, Guid studentId, CancellationToken ct)
    {
        await watchService.MarkWatchedAsync(resourceId, studentId, ct);
        return NoContent();
    }

    // --- Comments ---
    // Open to students like GrantAccess: the service checks enrollment/publication,
    // which lets the same thread component serve the staff and portal lesson pages.

    [HttpGet("{lessonId:guid}/comments")]
    [Authorize]
    public async Task<ActionResult<LessonCommentThreadDto>> GetComments(Guid lessonId, CancellationToken ct) =>
        Ok(await commentService.GetForLessonAsync(lessonId, ct));

    [HttpPost("{lessonId:guid}/comments")]
    [Authorize]
    public async Task<ActionResult<LessonCommentDto>> AddComment(
        Guid lessonId, AddLessonCommentRequest request, CancellationToken ct) =>
        Ok(await commentService.AddAsync(lessonId, request, ct));

    /// <summary>Closes (or reopens) the discussion: students can read but no longer post.</summary>
    [HttpPut("{lessonId:guid}/comments/closed")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LessonCommentThreadDto>> SetCommentsClosed(
        Guid lessonId, SetCommentsClosedRequest request, CancellationToken ct) =>
        Ok(await commentService.SetClosedAsync(lessonId, request, ct));

    [HttpDelete("{lessonId:guid}/comments/{commentId:guid}")]
    [Authorize]
    public async Task<IActionResult> DeleteComment(Guid lessonId, Guid commentId, CancellationToken ct)
    {
        await commentService.DeleteAsync(lessonId, commentId, ct);
        return NoContent();
    }

    [HttpPut("{lessonId:guid}/comments/{commentId:guid}/reaction")]
    [Authorize]
    public async Task<ActionResult<LessonCommentDto>> SetReaction(
        Guid lessonId, Guid commentId, SetReactionRequest request, CancellationToken ct) =>
        Ok(await commentService.SetReactionAsync(lessonId, commentId, request, ct));

    [HttpDelete("{lessonId:guid}/comments/{commentId:guid}/reaction")]
    [Authorize]
    public async Task<ActionResult<LessonCommentDto>> RemoveReaction(
        Guid lessonId, Guid commentId, CancellationToken ct) =>
        Ok(await commentService.RemoveReactionAsync(lessonId, commentId, ct));

    /// <summary>
    /// Range-enabled streaming authorized by the grant token (media elements cannot send
    /// JWTs). Served inline — there is deliberately no download endpoint for media.
    /// </summary>
    [HttpGet("resources/{resourceId:guid}/stream")]
    [AllowAnonymous]
    public async Task<IActionResult> Stream(Guid resourceId, [FromQuery] string token, CancellationToken ct)
    {
        var resource = await resourceService.OpenStreamAsync(resourceId, token, ct);
        Response.Headers.CacheControl = "private, no-store";
        // A video kept in object storage plays straight from the bucket: the token was
        // checked above, and the signed URL it earns expires like the grant does.
        if (resource.RedirectUrl is not null)
            return Redirect(resource.RedirectUrl);
        // A provider without signed URLs (TeraBox): relay its bytes, range by range.
        if (resource.ObjectKey is not null)
            return new Infrastructure.ObjectRangeResult(resource.ObjectKey, resource.ContentType);
        return PhysicalFile(resource.PhysicalPath, resource.ContentType, enableRangeProcessing: true);
    }
}
