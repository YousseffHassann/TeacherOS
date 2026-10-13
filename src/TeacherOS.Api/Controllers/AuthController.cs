using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Auth;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting("auth")] // brute-force protection: 15 requests/min per IP
public sealed class AuthController(IAuthService authService) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<ActionResult<RegisterResultDto>> Register(RegisterRequest request, CancellationToken ct) =>
        Ok(await authService.RegisterAsync(request, ct));

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct) =>
        Ok(await authService.LoginAsync(request, ct));

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken ct) =>
        Ok(await authService.RefreshAsync(request, ct));

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await authService.LogoutAsync(request, ct);
        return NoContent();
    }

    /// <summary>Always 202 regardless of whether the email exists (no enumeration).</summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await authService.ForgotPasswordAsync(request, ct);
        return Accepted();
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await authService.ResetPasswordAsync(request, ct);
        return NoContent();
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest request, CancellationToken ct) =>
        Ok(await authService.ChangePasswordAsync(request, ct));

    [HttpPost("change-email")]
    [Authorize]
    public async Task<ActionResult<AuthResponse>> ChangeEmail(ChangeEmailRequest request, CancellationToken ct) =>
        Ok(await authService.ChangeEmailAsync(request, ct));

    [HttpGet("telegram")]
    [Authorize]
    public async Task<ActionResult<TelegramStatusDto>> TelegramStatus(CancellationToken ct) =>
        Ok(await authService.GetTelegramStatusAsync(ct));

    [HttpPost("telegram/link-code")]
    [Authorize]
    public async Task<ActionResult<TelegramLinkCodeDto>> CreateTelegramLinkCode(CancellationToken ct) =>
        Ok(await authService.CreateTelegramLinkCodeAsync(ct));

    [HttpDelete("telegram")]
    [Authorize]
    public async Task<IActionResult> UnlinkTelegram(CancellationToken ct)
    {
        await authService.UnlinkTelegramAsync(ct);
        return NoContent();
    }
}
