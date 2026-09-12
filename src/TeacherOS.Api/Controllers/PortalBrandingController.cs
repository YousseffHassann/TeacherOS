using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// The center identity the portals wear (name, logo, accent colour, tagline). Read-only: the
/// teacher edits it under settings/branding. Open to every role of the center so the student
/// shell, the family shell and a staff preview all ask the same question.
/// </summary>
[ApiController]
[Route("api/v1/portal/branding")]
public sealed class PortalBrandingController(ICenterBrandingService service) : ControllerBase
{
    [HttpGet]
    [Authorize(Roles = $"{RoleNames.Student},{RoleNames.Parent},{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
    public async Task<ActionResult<PortalBrandingDto>> Get(CancellationToken ct) =>
        Ok(await service.GetPortalAsync(ct));

    /// <summary>
    /// Serves the center logo authorized by its signed token (img elements cannot send JWTs).
    /// Cacheable per user for a day — the URL changes whenever the logo is replaced.
    /// </summary>
    [HttpGet("{tenantId:guid}/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> Logo(Guid tenantId, [FromQuery] string token, CancellationToken ct)
    {
        var image = await service.OpenLogoAsync(tenantId, token, ct);
        Response.Headers.CacheControl = $"private, max-age={SignedImageUrls.CacheSeconds}";
        return PhysicalFile(image.PhysicalPath, image.ContentType);
    }
}
