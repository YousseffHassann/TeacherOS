using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/attendance")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class AttendanceController(
    IStudentQrCodeService qrCodeService,
    IAttendanceService attendanceService) : ControllerBase
{
    // --- Sessions ---

    [HttpPost("sessions")]
    public async Task<ActionResult<AttendanceSessionDto>> CreateSession(
        CreateAttendanceSessionRequest request, CancellationToken ct) =>
        Ok(await attendanceService.CreateSessionAsync(request, ct));

    [HttpGet("sessions")]
    public async Task<ActionResult<PagedResult<AttendanceSessionDto>>> GetSessions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? groupId = null,
        [FromQuery] Guid? lessonId = null,
        CancellationToken ct = default) =>
        Ok(await attendanceService.GetSessionsAsync(page, pageSize, groupId, lessonId, ct));

    [HttpGet("sessions/{sessionId:guid}")]
    public async Task<ActionResult<SessionDetailDto>> GetSession(Guid sessionId, CancellationToken ct) =>
        Ok(await attendanceService.GetSessionAsync(sessionId, ct));

    /// <summary>Bulk mark: send the whole class in one call; existing marks are overwritten.</summary>
    [HttpPost("sessions/{sessionId:guid}/records")]
    public async Task<ActionResult<SessionDetailDto>> MarkRecords(
        Guid sessionId, MarkRecordsRequest request, CancellationToken ct) =>
        Ok(await attendanceService.MarkRecordsAsync(sessionId, request, ct));

    /// <summary>End the lesson: saves any marks sent along, then marks everyone still unmarked
    /// Absent and alerts their parents. Sheets left open end on their own after a few hours.</summary>
    [HttpPost("sessions/{sessionId:guid}/end")]
    public async Task<ActionResult<SessionDetailDto>> EndSession(
        Guid sessionId, MarkRecordsRequest? request, CancellationToken ct) =>
        Ok(await attendanceService.EndSessionAsync(sessionId, request, ct));

    /// <summary>Scan a student's monthly QR pass to mark them Present in this session.</summary>
    [HttpPost("sessions/{sessionId:guid}/qr-checkin")]
    public async Task<ActionResult<QrSessionCheckinResult>> QrSessionCheckin(
        Guid sessionId, QrSessionCheckinRequest request, CancellationToken ct)
    {
        var result = await attendanceService.QrCheckinAsync(sessionId, request.Token, ct);
        return result.IsValid ? Ok(result) : UnprocessableEntity(result);
    }

    /// <summary>Mark a student Present using their external code when their QR pass is unavailable.</summary>
    [HttpPost("sessions/{sessionId:guid}/external-code-checkin")]
    public async Task<ActionResult<QrSessionCheckinResult>> ExternalCodeCheckin(
        Guid sessionId, ExternalCodeCheckinRequest request, CancellationToken ct)
    {
        var result = await attendanceService.ExternalCodeCheckinAsync(sessionId, request.ExternalCode, ct);
        return result.IsValid ? Ok(result) : UnprocessableEntity(result);
    }

    // --- Student summary (profile widget) ---

    [HttpGet("student/{studentId:guid}")]
    public async Task<ActionResult<StudentAttendanceSummaryDto>> GetStudentSummary(
        Guid studentId, CancellationToken ct) =>
        Ok(await attendanceService.GetStudentSummaryAsync(studentId, ct));

    // --- Standalone identity scan (kept from Phase 1; no session required) ---

    [HttpPost("qr-checkin")]
    public async Task<ActionResult<QrCheckinResult>> QrCheckin(QrCheckinRequest request, CancellationToken ct)
    {
        var result = await qrCodeService.ValidateTokenAsync(request.Token, ct);
        return result.IsValid ? Ok(result) : UnprocessableEntity(result);
    }
}
