using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Api.Jobs;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Knowledge;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Api.Controllers;

/// <summary>Teacher-side knowledge base: course materials that ground student Q&A.</summary>
[ApiController]
[Route("api/v1/knowledge")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class KnowledgeController(
    IKnowledgeBaseService knowledgeBase,
    IBackgroundJobClient backgroundJobs,
    ICurrentUser currentUser) : ControllerBase
{
    [HttpPost("upload")]
    public async Task<ActionResult<KnowledgeDocumentDto>> Upload(
        IFormFile file, [FromForm] Guid courseId, CancellationToken ct)
    {
        if (file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "The uploaded file is empty.", "الملف المرفوع فارغ."));

        var documentType = DetectType(file.FileName);
        await using var stream = file.OpenReadStream();
        var document = await knowledgeBase.CreateUploadAsync(
            stream, file.FileName, documentType, file.Length, courseId, ct);

        // Capture identity now — the background job runs with no HTTP principal.
        var tenantId = currentUser.TenantId!.Value;
        var userId = currentUser.UserId ?? Guid.Empty;
        var roles = currentUser.Roles.ToArray();
        backgroundJobs.Enqueue<KnowledgeIngestionJob>(job =>
            job.RunAsync(document.Id, tenantId, userId, roles, CancellationToken.None));

        return Ok(document);
    }

    public sealed record ImportFromLessonsRequest(Guid CourseId);

    [HttpPost("import-from-lessons")]
    public async Task<ActionResult<ImportFromLessonsResultDto>> ImportFromLessons(
        ImportFromLessonsRequest request, CancellationToken ct)
    {
        var result = await knowledgeBase.ImportFromLessonsAsync(request.CourseId, ct);

        var tenantId = currentUser.TenantId!.Value;
        var userId = currentUser.UserId ?? Guid.Empty;
        var roles = currentUser.Roles.ToArray();
        foreach (var documentId in result.DocumentIds)
            backgroundJobs.Enqueue<KnowledgeIngestionJob>(job =>
                job.RunAsync(documentId, tenantId, userId, roles, CancellationToken.None));

        return Ok(result);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<KnowledgeDocumentDto>>> List(
        [FromQuery] Guid courseId, CancellationToken ct) =>
        Ok(await knowledgeBase.ListAsync(courseId, ct));

    [HttpDelete("{documentId:guid}")]
    public async Task<IActionResult> Delete(Guid documentId, CancellationToken ct)
    {
        await knowledgeBase.DeleteAsync(documentId, ct);
        return NoContent();
    }

    private static DocumentType DetectType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".txt" or ".text" or ".md" => DocumentType.Text,
            ".docx" => DocumentType.Docx,
            ".pdf" => DocumentType.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" => DocumentType.Image,
            _ => throw new ConflictException(ValidationMessages.L(
                "Unsupported file type. Use PDF, Word (.docx), text, or images.",
                "نوع الملف غير مدعوم. استخدم PDF أو Word (.docx) أو نصًا أو صورًا.")),
        };
}

/// <summary>Student-portal Q&A over the course knowledge base.</summary>
[ApiController]
[Route("api/v1/portal/knowledge")]
[Authorize(Roles = RoleNames.Student)]
public sealed class PortalKnowledgeController(IKnowledgeAskService ask) : ControllerBase
{
    [HttpGet("courses")]
    public async Task<ActionResult<IReadOnlyList<AskableCourseDto>>> GetCourses(CancellationToken ct) =>
        Ok(await ask.GetMyCoursesAsync(ct));

    [HttpPost("ask")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("ai")]
    public async Task<ActionResult<AskResultDto>> Ask(AskRequest request, CancellationToken ct) =>
        Ok(await ask.AskAsync(request, ct));

    [HttpGet("history")]
    public async Task<ActionResult<IReadOnlyList<AskResultDto>>> GetHistory(
        [FromQuery] int take = 20, CancellationToken ct = default) =>
        Ok(await ask.GetMyHistoryAsync(take, ct));
}
