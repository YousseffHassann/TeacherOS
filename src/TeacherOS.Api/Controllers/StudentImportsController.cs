using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Bulk student creation from an .xlsx roster. Upload stages and validates; nothing is written
/// until <see cref="Commit"/>.
///
/// Deliberately NOT on the "ai" rate-limit policy even though the assistant drives it: that
/// policy allows 10 requests/minute per user, so upload + review + commit would spend three
/// permits per attempt and a teacher iterating on a bad sheet would lose the ability to chat.
///
/// Deliberately NOT PlatformAdmin, matching the assistant: that role bypasses tenant scoping.
/// </summary>
[ApiController]
[Route("api/v1/students/imports")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class StudentImportsController(IStudentImportService imports) : ControllerBase
{
    /// <summary>Slightly above the service's own 5 MB cap so an over-limit file is rejected by
    /// the service with a readable bilingual message rather than by the pipeline with a 413.</summary>
    private const int RequestBytes = 6_000_000;

    [HttpPost]
    [RequestSizeLimit(RequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestBytes)]
    public async Task<ActionResult<StudentImportBatchDto>> Upload(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await imports.UploadAsync(upload, ct));
    }

    [HttpGet("{batchId:guid}")]
    public async Task<ActionResult<StudentImportBatchDto>> Get(Guid batchId, CancellationToken ct) =>
        Ok(await imports.GetAsync(batchId, ct));

    /// <summary>Edit one staged row during review; the whole batch is re-validated.</summary>
    [HttpPut("{batchId:guid}/rows/{rowId:guid}")]
    public async Task<ActionResult<StudentImportBatchDto>> UpdateRow(
        Guid batchId, Guid rowId, UpdateStudentImportRowRequest request, CancellationToken ct) =>
        Ok(await imports.UpdateRowAsync(batchId, rowId, request, ct));

    /// <summary>Create every Ready row that was not skipped. Idempotent: rows already created by
    /// an interrupted commit are left alone rather than created a second time.</summary>
    [HttpPost("{batchId:guid}/commit")]
    public async Task<ActionResult<StudentImportBatchDto>> Commit(
        Guid batchId, CommitStudentImportRequest request, CancellationToken ct) =>
        Ok(await imports.CommitAsync(batchId, request, ct));

    [HttpDelete("{batchId:guid}")]
    public async Task<IActionResult> Discard(Guid batchId, CancellationToken ct)
    {
        await imports.DiscardAsync(batchId, ct);
        return NoContent();
    }
}
