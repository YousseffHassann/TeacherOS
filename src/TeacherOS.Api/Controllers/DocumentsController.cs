using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Api.Jobs;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Api.Controllers;

/// <summary>Uploads source documents and queues them for AI question extraction.</summary>
[ApiController]
[Route("api/v1/documents")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class DocumentsController(
    IQuestionBankService questionBank,
    IBackgroundJobClient backgroundJobs,
    ICurrentUser currentUser) : ControllerBase
{
    /// <summary>Stores the document, records it, and enqueues the extraction pipeline.
    /// Progress arrives over the document-processing SignalR hub.</summary>
    [HttpPost("upload")]
    public async Task<ActionResult<DocumentUploadDto>> Upload(
        IFormFile file, [FromForm] Guid subjectId, [FromForm] string? gradeLevel, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach a file to upload.", "أرفق ملفًا للرفع."));

        var documentType = DetectType(file.FileName);
        await using var stream = file.OpenReadStream();
        var document = await questionBank.CreateUploadAsync(
            stream, file.FileName, documentType, file.Length, subjectId, gradeLevel, ct);

        // Capture identity now — the background job runs with no HTTP principal.
        var tenantId = currentUser.TenantId!.Value;
        var userId = currentUser.UserId ?? Guid.Empty;
        var roles = currentUser.Roles.ToArray();
        backgroundJobs.Enqueue<DocumentIngestionJob>(job =>
            job.RunAsync(document.Id, tenantId, userId, roles, CancellationToken.None));

        return Ok(document);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<DocumentUploadDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await questionBank.ListDocumentsAsync(page, pageSize, ct));

    [HttpGet("{documentId:guid}")]
    public async Task<ActionResult<DocumentUploadDto>> Get(Guid documentId, CancellationToken ct) =>
        Ok(await questionBank.GetDocumentAsync(documentId, ct));

    private static DocumentType DetectType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".txt" or ".text" or ".md" => DocumentType.Text,
            ".docx" => DocumentType.Docx,
            ".pdf" => DocumentType.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" => DocumentType.Image,
            _ => throw new ConflictException(ValidationMessages.L(
                "Unsupported file type. Upload a Word (.docx), text, image, or PDF file.",
                "نوع ملف غير مدعوم. ارفع ملف Word (.docx) أو نص أو صورة أو PDF.")),
        };
}
