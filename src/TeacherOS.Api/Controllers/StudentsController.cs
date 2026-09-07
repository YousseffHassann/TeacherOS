using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Parents;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/students")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class StudentsController(
    IStudentService studentService,
    IStudentQrCodeService qrCodeService,
    IParentService parentService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<StudentListItemDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] bool? isActive = null,
        CancellationToken ct = default) =>
        Ok(await studentService.GetPagedAsync(page, pageSize, search, isActive, ct));

    [HttpGet("{studentId:guid}")]
    public async Task<ActionResult<StudentDto>> GetById(Guid studentId, CancellationToken ct) =>
        Ok(await studentService.GetByIdAsync(studentId, ct));

    [HttpPost]
    public async Task<ActionResult<StudentCreatedDto>> Create(CreateStudentRequest request, CancellationToken ct)
    {
        var result = await studentService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { studentId = result.Student.Id }, result);
    }

    [HttpPut("{studentId:guid}")]
    public async Task<ActionResult<StudentDto>> Update(Guid studentId, UpdateStudentRequest request, CancellationToken ct) =>
        Ok(await studentService.UpdateAsync(studentId, request, ct));

    [HttpDelete("{studentId:guid}")]
    public async Task<IActionResult> Delete(Guid studentId, CancellationToken ct)
    {
        await studentService.DeleteAsync(studentId, ct);
        return NoContent();
    }

    /// <summary>Resets the portal password to the student's phone number and sends the
    /// email + password to that phone over WhatsApp.</summary>
    [HttpPost("{studentId:guid}/credentials/send")]
    public async Task<ActionResult<StudentCredentialsDto>> SendCredentials(Guid studentId, CancellationToken ct) =>
        Ok(await studentService.SendCredentialsAsync(studentId, ct));

    // --- Parents linking ---

    [HttpGet("{studentId:guid}/parents")]
    public async Task<ActionResult<IReadOnlyList<ParentDto>>> GetParents(Guid studentId, CancellationToken ct) =>
        Ok(await parentService.GetForStudentAsync(studentId, ct));

    [HttpPost("{studentId:guid}/parents/{parentId:guid}")]
    public async Task<IActionResult> LinkParent(Guid studentId, Guid parentId, LinkParentRequest request, CancellationToken ct)
    {
        await parentService.LinkToStudentAsync(studentId, parentId, request, ct);
        return NoContent();
    }

    [HttpDelete("{studentId:guid}/parents/{parentId:guid}")]
    public async Task<IActionResult> UnlinkParent(Guid studentId, Guid parentId, CancellationToken ct)
    {
        await parentService.UnlinkFromStudentAsync(studentId, parentId, ct);
        return NoContent();
    }

    // --- Portal account ---

    [HttpGet("{studentId:guid}/portal-account")]
    public async Task<ActionResult<PortalAccountDto>> GetPortalAccount(
        Guid studentId, [FromServices] IStudentPortalService portalService, CancellationToken ct) =>
        Ok(await portalService.GetAccountStatusAsync(studentId, ct));

    [HttpPost("{studentId:guid}/portal-account")]
    public async Task<ActionResult<PortalAccountDto>> CreatePortalAccount(
        Guid studentId, CreatePortalAccountRequest request,
        [FromServices] IStudentPortalService portalService, CancellationToken ct) =>
        Ok(await portalService.CreateAccountAsync(studentId, request, ct));

    // --- Video watch progress ---

    /// <summary>The student's progress on every published video delivered to them, grouped by lesson.</summary>
    [HttpGet("{studentId:guid}/watch-report")]
    public async Task<ActionResult<StudentWatchReportDto>> GetWatchReport(
        Guid studentId, [FromServices] ILessonWatchService watchService, CancellationToken ct) =>
        Ok(await watchService.GetStudentReportAsync(studentId, ct));

    // --- Payments ---

    [HttpGet("{studentId:guid}/payment-status")]
    public async Task<ActionResult<StudentPaymentStatusDto>> GetPaymentStatus(
        Guid studentId, [FromServices] IPaymentService paymentService, CancellationToken ct) =>
        Ok(await paymentService.GetStudentStatusAsync(studentId, ct));

    [HttpPost("{studentId:guid}/subscriptions")]
    public async Task<IActionResult> Subscribe(
        Guid studentId, SubscribeRequest request,
        [FromServices] IPaymentService paymentService, CancellationToken ct)
    {
        await paymentService.SubscribeAsync(studentId, request, ct);
        return NoContent();
    }

    [HttpDelete("subscriptions/{subscriptionId:guid}")]
    public async Task<IActionResult> EndSubscription(
        Guid subscriptionId, [FromServices] IPaymentService paymentService, CancellationToken ct)
    {
        await paymentService.EndSubscriptionAsync(subscriptionId, ct);
        return NoContent();
    }

    // --- Monthly QR pass ---

    /// <summary>Current month's QR pass (created on first request each month).</summary>
    [HttpGet("{studentId:guid}/qr-code")]
    public async Task<ActionResult<StudentQrCodeDto>> GetQrCode(Guid studentId, CancellationToken ct) =>
        Ok(await qrCodeService.GetOrCreateCurrentAsync(studentId, ct));

    /// <summary>The same pass as a printable PNG.</summary>
    [HttpGet("{studentId:guid}/qr-code/image")]
    public async Task<IActionResult> GetQrCodeImage(Guid studentId, CancellationToken ct)
    {
        var dto = await qrCodeService.GetOrCreateCurrentAsync(studentId, ct);
        return File(Convert.FromBase64String(dto.PngBase64), "image/png");
    }

    /// <summary>Revokes the current code and issues a fresh one (compromised/lost pass).</summary>
    [HttpPost("{studentId:guid}/qr-code/regenerate")]
    public async Task<ActionResult<StudentQrCodeDto>> RegenerateQrCode(Guid studentId, CancellationToken ct) =>
        Ok(await qrCodeService.RegenerateAsync(studentId, ct));

    /// <summary>Every printable pass for the current month — all active center students, or
    /// one group — with the center name and logo, in one response for the bulk card print.
    /// Missing passes are minted here, like the single-student read.</summary>
    [HttpGet("qr-cards")]
    public async Task<ActionResult<StudentQrCardSheetDto>> GetQrCards(
        [FromQuery] Guid? groupId, CancellationToken ct) =>
        Ok(await qrCodeService.GetOrCreateCardSheetAsync(groupId, ct));
}
