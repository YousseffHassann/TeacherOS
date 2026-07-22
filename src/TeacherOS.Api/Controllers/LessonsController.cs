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
    ILessonCommentService commentService) : ControllerBase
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

    // --- Protected resources ---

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

    // --- Comments ---
    // Open to students like GrantAccess: the service checks enrollment/publication,
    // which lets the same thread component serve the staff and portal lesson pages.

    [HttpGet("{lessonId:guid}/comments")]
    [Authorize]
    public async Task<ActionResult<IReadOnlyList<LessonCommentDto>>> GetComments(Guid lessonId, CancellationToken ct) =>
        Ok(await commentService.GetForLessonAsync(lessonId, ct));

    [HttpPost("{lessonId:guid}/comments")]
    [Authorize]
    public async Task<ActionResult<LessonCommentDto>> AddComment(
        Guid lessonId, AddLessonCommentRequest request, CancellationToken ct) =>
        Ok(await commentService.AddAsync(lessonId, request, ct));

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
        return PhysicalFile(resource.PhysicalPath, resource.ContentType, enableRangeProcessing: true);
    }
}
