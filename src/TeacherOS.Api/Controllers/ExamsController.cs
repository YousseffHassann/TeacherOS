using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/exams")]
public sealed class ExamsController(
    IExamService examService,
    IExamAttemptService attemptService,
    IExamGenerationService examGenerationService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    // --- Teacher: builder ---

    /// <summary>Generates a Draft exam from the approved question bank.</summary>
    [HttpPost("generate")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamDto>> Generate(GenerateExamRequest request, CancellationToken ct)
    {
        var exam = await examGenerationService.GenerateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { examId = exam.Id }, exam);
    }

    [HttpGet]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<PagedResult<ExamListItemDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? courseId = null,
        CancellationToken ct = default) =>
        Ok(await examService.GetPagedAsync(page, pageSize, courseId, ct));

    [HttpGet("{examId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamDto>> GetById(Guid examId, CancellationToken ct) =>
        Ok(await examService.GetByIdAsync(examId, ct));

    [HttpPost]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamDto>> Create(ExamPayload payload, CancellationToken ct)
    {
        var exam = await examService.CreateAsync(payload, ct);
        return CreatedAtAction(nameof(GetById), new { examId = exam.Id }, exam);
    }

    [HttpPut("{examId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamDto>> Update(Guid examId, ExamPayload payload, CancellationToken ct) =>
        Ok(await examService.UpdateAsync(examId, payload, ct));

    [HttpDelete("{examId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> Delete(Guid examId, CancellationToken ct)
    {
        await examService.DeleteAsync(examId, ct);
        return NoContent();
    }

    // --- Teacher: results & manual grading ---

    [HttpGet("{examId:guid}/results")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamResultsDto>> GetResults(Guid examId, CancellationToken ct) =>
        Ok(await attemptService.GetResultsAsync(examId, ct));

    [HttpGet("attempts/{attemptId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<AttemptReviewDto>> GetAttempt(Guid attemptId, CancellationToken ct) =>
        Ok(await attemptService.GetAttemptAsync(attemptId, ct));

    [HttpPost("attempts/{attemptId:guid}/grade/{questionId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<AttemptReviewDto>> GradeAnswer(
        Guid attemptId, Guid questionId, GradeAnswerRequest request, CancellationToken ct) =>
        Ok(await attemptService.GradeAnswerAsync(attemptId, questionId, request, ct));

    // --- Student: attempt flow (enrollment + availability enforced in the service) ---

    [HttpPost("{examId:guid}/start")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptDto>> Start(Guid examId, CancellationToken ct) =>
        Ok(await attemptService.StartAsync(examId, ct));

    [HttpPost("{examId:guid}/submit")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptResultDto>> Submit(Guid examId, SubmitAttemptRequest request, CancellationToken ct) =>
        Ok(await attemptService.SubmitAsync(examId, request, ct));

    [HttpGet("{examId:guid}/my-review")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptReviewDto>> MyReview(Guid examId, CancellationToken ct) =>
        Ok(await attemptService.GetMyPassedAttemptAsync(examId, ct));

    // --- Question figures (images) ---

    /// <summary>Attaches a figure image directly to a saved exam question (multipart: file +
    /// optional caption). Rejected once the exam has attempts, like any question edit.</summary>
    [HttpPost("{examId:guid}/questions/{questionId:guid}/images")]
    [Authorize(Roles = Staff)]
    [RequestSizeLimit(10_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_000_000)]
    public async Task<ActionResult<QuestionImageDto>> UploadQuestionImage(
        Guid examId, Guid questionId, IFormFile file, [FromForm] string? caption, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await examService.AddQuestionImageAsync(examId, questionId, upload, caption, ct));
    }

    /// <summary>
    /// Serves an exam question image authorized by its stream token (img elements cannot send
    /// JWTs; the short-lived tokened URL arrives inside the exam and attempt DTOs).
    /// </summary>
    [HttpGet("question-images/{imageId:guid}/stream")]
    [AllowAnonymous]
    public async Task<IActionResult> StreamQuestionImage(Guid imageId, [FromQuery] string token, CancellationToken ct)
    {
        var image = await examService.OpenQuestionImageStreamAsync(imageId, token, ct);
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(image.PhysicalPath, image.ContentType, enableRangeProcessing: true);
    }
}
