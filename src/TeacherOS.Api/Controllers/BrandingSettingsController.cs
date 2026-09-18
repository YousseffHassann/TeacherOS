using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>Per-center branding: the logo printed on student QR cards, plus the identity
/// (accent colour, tagline) the student and parent portals wear.</summary>
[ApiController]
[Route("api/v1/settings/branding")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin}")]
public sealed class BrandingSettingsController(ICenterBrandingService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CenterBrandingDto>> Get(CancellationToken ct) =>
        Ok(await service.GetAsync(ct));

    /// <summary>Replaces the center logo (multipart: file). PNG, JPG or WebP up to 2 MB.</summary>
    [HttpPut("logo")]
    [RequestSizeLimit(3_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 3_000_000)]
    public async Task<ActionResult<CenterBrandingDto>> UploadLogo(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ConflictException(ValidationMessages.L(
                "Attach an image to upload.", "أرفق صورة للرفع."));

        await using var stream = file.OpenReadStream();
        var upload = new FileUpload(stream, file.FileName, file.ContentType, file.Length);
        return Ok(await service.UploadLogoAsync(upload, ct));
    }

    [HttpDelete("logo")]
    public async Task<ActionResult<CenterBrandingDto>> RemoveLogo(CancellationToken ct) =>
        Ok(await service.RemoveLogoAsync(ct));

    /// <summary>Sets the portal accent colour ("#rrggbb", blank = default) and the bilingual tagline.</summary>
    [HttpPut("identity")]
    public async Task<ActionResult<CenterBrandingDto>> UpdateIdentity(UpdateCenterIdentityRequest request, CancellationToken ct) =>
        Ok(await service.UpdateIdentityAsync(request, ct));
}
