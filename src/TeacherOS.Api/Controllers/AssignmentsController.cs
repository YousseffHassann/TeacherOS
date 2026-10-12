using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/assignments")]
public sealed class AssignmentsController(IAssignmentService assignmentService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    [HttpGet]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<PagedResult<AssignmentListItemDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? courseId = null,
        [FromQuery] Guid? groupId = null,
        CancellationToken ct = default) =>
        Ok(await assignmentService.GetPagedAsync(page, pageSize, courseId, groupId, ct));

    [HttpGet("{assignmentId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<AssignmentDto>> GetById(Guid assignmentId, CancellationToken ct) =>
        Ok(await assignmentService.GetByIdAsync(assignmentId, ct));

    [HttpPost]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<AssignmentDto>> Create(AssignmentPayload payload, CancellationToken ct)
    {
        var assignment = await assignmentService.CreateAsync(payload, ct);
        return CreatedAtAction(nameof(GetById), new { assignmentId = assignment.Id }, assignment);
    }

    [HttpPut("{assignmentId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<AssignmentDto>> Update(Guid assignmentId, AssignmentPayload payload, CancellationToken ct) =>
        Ok(await assignmentService.UpdateAsync(assignmentId, payload, ct));

    [HttpDelete("{assignmentId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> Delete(Guid assignmentId, CancellationToken ct)
    {
        await assignmentService.DeleteAsync(assignmentId, ct);
        return NoContent();
    }

    /// <summary>Grading roster: every targeted student with their submission (or lack of one).</summary>
    [HttpGet("{assignmentId:guid}/submissions")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<IReadOnlyList<SubmissionRosterEntry>>> GetSubmissions(Guid assignmentId, CancellationToken ct) =>
        Ok(await assignmentService.GetSubmissionsAsync(assignmentId, ct));

    [HttpPost("{assignmentId:guid}/grade/{studentId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> Grade(Guid assignmentId, Guid studentId, GradeSubmissionRequest request, CancellationToken ct)
    {
        await assignmentService.GradeAsync(assignmentId, studentId, request, ct);
        return NoContent();
    }

    /// <summary>Reminds students (and their parents) who have not submitted yet.</summary>
    [HttpPost("{assignmentId:guid}/remind")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ReminderResultDto>> Remind(
        Guid assignmentId, [FromServices] INotificationService notificationService, CancellationToken ct) =>
        Ok(await notificationService.SendHomeworkRemindersAsync(assignmentId, ct));

    /// <summary>Student endpoint (enrollment enforced in the service).</summary>
    [HttpPost("{assignmentId:guid}/submit")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<IActionResult> Submit(Guid assignmentId, SubmitAssignmentRequest request, CancellationToken ct)
    {
        await assignmentService.SubmitAsync(assignmentId, request, ct);
        return NoContent();
    }

    /// <summary>Student: attaches a photo of written homework to their answer (multipart: file).</summary>
    [HttpPost("{assignmentId:guid}/answer-photos")]
    [Authorize(Roles = RoleNames.Student)]
    [RequestSizeLimit(10_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_000_000)]
    public async Task<ActionResult<AnswerPhotoDto>> UploadAnswerPhoto(
        Guid assignmentId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await assignmentService.AddAnswerPhotoAsync(assignmentId, upload, ct));
    }

    [HttpDelete("{assignmentId:guid}/answer-photos/{photoId:guid}")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<IActionResult> RemoveAnswerPhoto(Guid assignmentId, Guid photoId, CancellationToken ct)
    {
        await assignmentService.RemoveAnswerPhotoAsync(assignmentId, photoId, ct);
        return NoContent();
    }
}
