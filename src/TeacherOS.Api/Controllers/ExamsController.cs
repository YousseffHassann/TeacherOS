using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Api.Jobs;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/exams")]
public sealed class ExamsController(
    IExamService examService,
    IExamAttemptService attemptService,
    IEssayGradingService essayGradingService,
    IExamGenerationService examGenerationService,
    IExamForecastService forecastService,
    IBackgroundJobClient backgroundJobs,
    ICurrentUser currentUser) : ControllerBase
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

    /// <summary>Sets or clears an essay question's model answer — the marking guide the AI
    /// grades against. Allowed even after attempts exist (students never see it during the exam).</summary>
    [HttpPut("{examId:guid}/questions/{questionId:guid}/model-answer")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamQuestionDto>> SetModelAnswer(
        Guid examId, Guid questionId, SetModelAnswerRequest request, CancellationToken ct) =>
        Ok(await examService.SetModelAnswerAsync(examId, questionId, request.ModelAnswer, ct));

    /// <summary>Retags questions with mastery-map topics. Allowed after attempts too: students never
    /// see a topic, it only decides where their answers count.</summary>
    [HttpPut("{examId:guid}/question-topics")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamDto>> SetQuestionTopics(
        Guid examId, SetQuestionTopicsRequest request, CancellationToken ct) =>
        Ok(await examService.SetQuestionTopicsAsync(examId, request, ct));

    // --- Forecast (from the mastery map) ---

    /// <summary>Each student's expected score from their topic mastery; for an exam already
    /// taken, the forecast made as each attempt started next to the actual result.</summary>
    [HttpGet("{examId:guid}/forecast")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ExamForecastDto>> GetForecast(Guid examId, CancellationToken ct) =>
        Ok(await forecastService.GetExamForecastAsync(examId, ct));

    /// <summary>The signed-in student's forecasts for the published exams still ahead of them.</summary>
    [HttpGet("my-forecasts")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<IReadOnlyList<MyExamForecastDto>>> GetMyForecasts(CancellationToken ct) =>
        Ok(await forecastService.GetMyForecastsAsync(ct));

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

    // --- Teacher: AI grading of essays (one model call per attempt; rate-limited like AI tools) ---

    /// <summary>AI-grades every pending essay answer across the exam's submitted attempts.
    /// Scores are marked as AI-graded and stay open for the teacher's review.</summary>
    [HttpPost("{examId:guid}/ai-grade")]
    [Authorize(Roles = Staff)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<AiGradingResultDto>> AiGradeExam(
        Guid examId, AiGradeRequest request, CancellationToken ct) =>
        Ok(await essayGradingService.GradeExamAsync(examId, request, ct));

    /// <summary>AI-grades one attempt's pending essay answers and returns the refreshed review.</summary>
    [HttpPost("attempts/{attemptId:guid}/ai-grade")]
    [Authorize(Roles = Staff)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<AttemptReviewDto>> AiGradeAttempt(
        Guid attemptId, AiGradeRequest request, CancellationToken ct)
    {
        await essayGradingService.GradeAttemptAsync(attemptId, request, ct);
        return Ok(await attemptService.GetAttemptAsync(attemptId, ct));
    }

    // --- Student: attempt flow (enrollment + availability enforced in the service) ---

    [HttpPost("{examId:guid}/start")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptDto>> Start(Guid examId, CancellationToken ct) =>
        Ok(await attemptService.StartAsync(examId, ct));

    [HttpPost("{examId:guid}/submit")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptResultDto>> Submit(Guid examId, SubmitAttemptRequest request, CancellationToken ct)
    {
        var result = await attemptService.SubmitAsync(examId, request, ct);

        // Essays with a model answer are AI-graded in the background so the submit itself stays
        // fast and never fails on a provider hiccup. The job is a no-op when nothing qualifies.
        if (result.PendingManualGrading)
        {
            // Capture identity now — the background job runs with no HTTP principal.
            var tenantId = currentUser.TenantId!.Value;
            var userId = currentUser.UserId ?? Guid.Empty;
            var roles = currentUser.Roles.ToArray();
            backgroundJobs.Enqueue<EssayGradingJob>(job =>
                job.RunAsync(result.AttemptId, tenantId, userId, roles, CancellationToken.None));
        }

        return Ok(result);
    }

    [HttpGet("{examId:guid}/my-review")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<AttemptReviewDto>> MyReview(Guid examId, CancellationToken ct) =>
        Ok(await attemptService.GetMyReviewAsync(examId, ct));

    /// <summary>Attaches a photo (handwritten working, a drawing on paper) to the student's
    /// answer to one question of their open attempt (multipart: file).</summary>
    [HttpPost("{examId:guid}/questions/{questionId:guid}/answer-photos")]
    [Authorize(Roles = RoleNames.Student)]
    [RequestSizeLimit(10_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_000_000)]
    public async Task<ActionResult<AnswerPhotoDto>> UploadAnswerPhoto(
        Guid examId, Guid questionId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await attemptService.AddAnswerPhotoAsync(examId, questionId, upload, ct));
    }

    [HttpDelete("{examId:guid}/answer-photos/{photoId:guid}")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<IActionResult> RemoveAnswerPhoto(Guid examId, Guid photoId, CancellationToken ct)
    {
        await attemptService.RemoveAnswerPhotoAsync(examId, photoId, ct);
        return NoContent();
    }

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
