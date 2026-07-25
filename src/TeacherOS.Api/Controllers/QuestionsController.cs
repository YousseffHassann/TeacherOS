using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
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
}
