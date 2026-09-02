using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Student self-signup via shareable registration links. The teacher half manages links and
/// approves/rejects signups; the "public/" endpoints are anonymous — the link token is the
/// only credential — and rate-limited like the auth endpoints to blunt abuse.
/// </summary>
[ApiController]
[Route("api/v1/registration")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class StudentRegistrationController(IStudentRegistrationService service) : ControllerBase
{
    // --- Teacher-facing ---

    [HttpGet("links")]
    public async Task<ActionResult<IReadOnlyList<RegistrationLinkDto>>> GetLinks(CancellationToken ct) =>
        Ok(await service.GetLinksAsync(ct));

    [HttpPost("links")]
    public async Task<ActionResult<RegistrationLinkDto>> CreateLink(
        CreateRegistrationLinkRequest request, CancellationToken ct) =>
        Ok(await service.CreateLinkAsync(request, ct));

    [HttpPost("links/{linkId:guid}/revoke")]
    public async Task<ActionResult<RegistrationLinkDto>> RevokeLink(Guid linkId, CancellationToken ct) =>
        Ok(await service.RevokeLinkAsync(linkId, ct));

    [HttpGet("pending")]
    public async Task<ActionResult<IReadOnlyList<PendingSignupDto>>> GetPending(CancellationToken ct) =>
        Ok(await service.GetPendingAsync(ct));

    [HttpPost("pending/{studentId:guid}/approve")]
    public async Task<ActionResult<ApproveSignupResultDto>> Approve(Guid studentId, CancellationToken ct) =>
        Ok(await service.ApproveAsync(studentId, ct));

    [HttpPost("pending/{studentId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid studentId, CancellationToken ct)
    {
        await service.RejectAsync(studentId, ct);
        return NoContent();
    }

    // --- Public (the signup page) ---

    [HttpGet("public/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<RegistrationLinkInfoDto>> GetLinkInfo(string token, CancellationToken ct) =>
        Ok(await service.GetLinkInfoAsync(token, ct));

    [HttpPost("public/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<SignupResultDto>> SignUp(
        string token, StudentSignupRequest request, CancellationToken ct) =>
        Ok(await service.SignUpAsync(token, request, ct));
}
