using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/license")]
public sealed class LicenseController(ILicenseService licenseService) : ControllerBase
{
    /// <summary>License health for the UI banner; intentionally reachable when the license is expired.</summary>
    [HttpGet("status")]
    [AllowAnonymous]
    public ActionResult<LicenseStatus> GetStatus() => Ok(licenseService.GetStatus());
}
