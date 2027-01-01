using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

public sealed record ReviewQuestionRequest(bool Approve);

/// <summary>Searches the question bank and drives the teacher-review gate.</summary>
[ApiController]
[Route("api/v1/questions")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class QuestionsController(
    IQuestionBankService questionBank,
    IQuestionSemanticService semanticService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<QuestionSummaryDto>>> Search(
        [FromQuery] QuestionSearchRequest request, CancellationToken ct) =>
        Ok(await questionBank.SearchAsync(request, ct));

    /// <summary>Semantic (embedding-similarity) search over the bank for a free-text query.</summary>
    [HttpGet("semantic-search")]
    public async Task<ActionResult<PagedResult<QuestionSummaryDto>>> SemanticSearch(
        [FromQuery] string q, [FromQuery] Guid? subjectId, [FromQuery] int topK = 20, CancellationToken ct = default) =>
        Ok(await semanticService.SemanticSearchAsync(q, subjectId, topK, ct));

    [HttpGet("{questionId:guid}")]
    public async Task<ActionResult<QuestionDetailDto>> Get(Guid questionId, CancellationToken ct) =>
        Ok(await questionBank.GetAsync(questionId, ct));

    /// <summary>Adds a teacher-authored question straight to the bank (already approved).</summary>
    [HttpPost]
    public async Task<ActionResult<QuestionDetailDto>> Create(CreateQuestionRequest request, CancellationToken ct)
    {
        var created = await questionBank.CreateManualAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { questionId = created.Id }, created);
    }

    /// <summary>Approves or rejects a pending extracted question.</summary>
    [HttpPost("{questionId:guid}/review")]
    public async Task<IActionResult> Review(Guid questionId, ReviewQuestionRequest request, CancellationToken ct)
    {
        await questionBank.ReviewAsync(questionId, request.Approve, ct);
        return NoContent();
    }

    /// <summary>Sets the correct answer of a question, e.g. one extracted from a paper with no key.</summary>
    [HttpPut("{questionId:guid}/answer")]
    public async Task<ActionResult<QuestionDetailDto>> SetAnswer(
        Guid questionId, SetQuestionAnswerRequest request, CancellationToken ct) =>
        Ok(await questionBank.SetAnswerAsync(questionId, request, ct));

    // --- Question figures (images) ---

    /// <summary>Attaches a figure image to a question (multipart: file + optional caption).</summary>
    [HttpPost("{questionId:guid}/images")]
    [RequestSizeLimit(10_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_000_000)]
    public async Task<ActionResult<QuestionImageDto>> UploadImage(
        Guid questionId, IFormFile file, [FromForm] string? caption, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await questionBank.AddImageAsync(questionId, upload, caption, ct));
    }

    /// <summary>Detaches a figure from a question (its file is deleted once unreferenced).</summary>
    [HttpDelete("{questionId:guid}/images/{imageId:guid}")]
    public async Task<IActionResult> DeleteImage(Guid questionId, Guid imageId, CancellationToken ct)
    {
        await questionBank.RemoveImageAsync(questionId, imageId, ct);
        return NoContent();
    }

    /// <summary>
    /// Serves an image authorized by its stream token (img elements cannot send JWTs; the
    /// short-lived tokened URL arrives inside the question DTOs).
    /// </summary>
    [HttpGet("images/{imageId:guid}/stream")]
    [AllowAnonymous]
    public async Task<IActionResult> StreamImage(Guid imageId, [FromQuery] string token, CancellationToken ct)
    {
        var image = await questionBank.OpenImageStreamAsync(imageId, token, ct);
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(image.PhysicalPath, image.ContentType, enableRangeProcessing: true);
    }
}
