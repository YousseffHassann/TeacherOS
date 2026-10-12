using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Assessments;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Serves the photos students attach to their exam answers and homework. Uploading and removing
/// live with the exam and assignment endpoints, where the rules about who may do so are.
/// </summary>
[ApiController]
[Route("api/v1/answer-photos")]
public sealed class AnswerPhotosController(AnswerPhotoStore answerPhotos) : ControllerBase
{
    /// <summary>
    /// Streams one photo, authorized by its stream token (img elements cannot send JWTs; the
    /// short-lived tokened URL arrives inside the attempt, review and assignment DTOs).
    /// </summary>
    [HttpGet("{photoId:guid}/stream")]
    [AllowAnonymous]
    public async Task<IActionResult> Stream(Guid photoId, [FromQuery] string token, CancellationToken ct)
    {
        var photo = await answerPhotos.OpenStreamAsync(photoId, token, ct);
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(photo.PhysicalPath, photo.ContentType, enableRangeProcessing: true);
    }
}
