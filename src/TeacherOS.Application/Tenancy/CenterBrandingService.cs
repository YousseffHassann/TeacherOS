using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Tenancy;

/// <summary>
/// The center's identity as the teacher edits it: bilingual name, the logo (as a data: URL so
/// the QR card print sheet needs no second, tokened image request per card and prints exactly
/// what the screen shows), plus the portal identity — accent colour and tagline.
/// </summary>
public sealed record CenterBrandingDto(
    string CenterName,
    string? CenterNameAr,
    bool HasLogo,
    string? LogoDataUrl,
    string? AccentColor = null,
    string? Tagline = null,
    string? TaglineAr = null);

/// <summary>Portal identity edits. Null/blank accent restores the default; blank taglines hide the line.</summary>
public sealed record UpdateCenterIdentityRequest(string? AccentColor, string? Tagline, string? TaglineAr);

/// <summary>
/// The center identity the student and parent portals wear: names, a signed logo URL for a
/// plain img tag (see <see cref="ISignedImageUrls"/>), the accent colour and the tagline.
/// </summary>
public sealed record PortalBrandingDto(
    string CenterName,
    string? CenterNameAr,
    string TenantType,
    bool HasLogo,
    string? LogoUrl,
    string? AccentColor,
    string? Tagline,
    string? TaglineAr);

public interface ICenterBrandingService
{
    Task<CenterBrandingDto> GetAsync(CancellationToken ct = default);

    /// <summary>Stores a new logo (PNG/JPG/WebP, up to 2 MB) and discards the previous file.</summary>
    Task<CenterBrandingDto> UploadLogoAsync(FileUpload upload, CancellationToken ct = default);

    Task<CenterBrandingDto> RemoveLogoAsync(CancellationToken ct = default);

    /// <summary>Sets the portal accent colour ("#rrggbb") and the bilingual tagline.</summary>
    Task<CenterBrandingDto> UpdateIdentityAsync(UpdateCenterIdentityRequest request, CancellationToken ct = default);

    /// <summary>The caller's center identity for the portals (students, parents and staff alike).</summary>
    Task<PortalBrandingDto> GetPortalAsync(CancellationToken ct = default);

    /// <summary>Resolves a logo request authorized by its signed token (no JWT on image requests).</summary>
    Task<ResourceStream> OpenLogoAsync(Guid tenantId, string token, CancellationToken ct = default);
}

public sealed partial class CenterBrandingService(
    IRepository<Tenant> tenants,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    IStreamTokenService streamTokens,
    ISignedImageUrls imageUrls,
    IUnitOfWork unitOfWork) : ICenterBrandingService
{
    public const long MaxLogoBytes = 2 * 1024 * 1024;
    public const int MaxTaglineLength = 120;
    private const string StorageCategory = "center-logos";

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    /// <summary>Allowed logo types with their trusted content types (never the client's header).
    /// SVG is deliberately excluded: it can carry script, and the logo is embedded in pages.</summary>
    private static readonly Dictionary<string, string> LogoContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
        };

    public async Task<CenterBrandingDto> GetAsync(CancellationToken ct = default) =>
        await ToDtoAsync(await RequireTenantAsync(ct), ct);

    public async Task<CenterBrandingDto> UploadLogoAsync(FileUpload upload, CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !LogoContentTypes.TryGetValue(extension, out var contentType))
            throw new ConflictException(ValidationMessages.L(
                "The logo must be a PNG, JPG or WebP image.",
                "يجب أن يكون الشعار صورة PNG أو JPG أو WebP."));
        if (upload.Length <= 0 || upload.Length > MaxLogoBytes)
            throw TooLargeOrEmpty();

        // Buffer first: the signature is checked before a single byte reaches storage, and the
        // declared length is never trusted over what was actually sent.
        using var buffer = new MemoryStream();
        await upload.Content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0 || buffer.Length > MaxLogoBytes)
            throw TooLargeOrEmpty();
        if (!ImageSignature.Matches(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), contentType))
            throw new ConflictException(ValidationMessages.L(
                "The file is not a valid image.", "الملف ليس صورة صالحة."));

        buffer.Position = 0;
        var storedPath = await fileStorage.SaveAsync(StorageCategory, extension, buffer, ct);
        var previous = tenant.LogoStoragePath;
        tenant.LogoStoragePath = storedPath;
        tenant.LogoContentType = contentType;
        await unitOfWork.SaveChangesAsync(ct);

        // Only once the replacement is committed: a failed save must not leave the center logo-less.
        if (previous is not null)
            fileStorage.Delete(previous);

        return await ToDtoAsync(tenant, ct);
    }

    public async Task<CenterBrandingDto> RemoveLogoAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        var previous = tenant.LogoStoragePath;
        tenant.LogoStoragePath = null;
        tenant.LogoContentType = null;
        await unitOfWork.SaveChangesAsync(ct);

        if (previous is not null)
            fileStorage.Delete(previous);

        return await ToDtoAsync(tenant, ct);
    }

    public async Task<CenterBrandingDto> UpdateIdentityAsync(UpdateCenterIdentityRequest request, CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);

        var accent = request.AccentColor?.Trim();
        if (!string.IsNullOrEmpty(accent) && !HexColor().IsMatch(accent))
            throw new ConflictException(ValidationMessages.L(
                "The accent colour must be a hex value like #2757c7.",
                "يجب أن يكون لون الهوية بصيغة hex مثل ‎#2757c7."));

        tenant.BrandAccentColor = string.IsNullOrEmpty(accent) ? null : accent.ToLowerInvariant();
        tenant.BrandTagline = CleanTagline(request.Tagline);
        tenant.BrandTaglineAr = CleanTagline(request.TaglineAr);
        await unitOfWork.SaveChangesAsync(ct);

        return await ToDtoAsync(tenant, ct);
    }

    public async Task<PortalBrandingDto> GetPortalAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        // A row pointing at a file that is gone simply renders without a logo (monogram instead).
        var logoPath = tenant.LogoStoragePath is not null && fileStorage.Exists(tenant.LogoStoragePath)
            ? tenant.LogoStoragePath
            : null;
        return new PortalBrandingDto(
            tenant.Name,
            tenant.NameAr,
            tenant.Type.ToString(),
            logoPath is not null,
            imageUrls.CenterLogo(tenant.Id, logoPath),
            tenant.BrandAccentColor,
            tenant.BrandTagline,
            tenant.BrandTaglineAr);
    }

    public async Task<ResourceStream> OpenLogoAsync(Guid tenantId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, tenantId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Image token is invalid.");

        // Tenants are not tenant-owned (no query filter); the token is the authorization.
        var logo = await tenants.Query()
            .Where(t => t.Id == tenantId)
            .Select(t => new { t.LogoStoragePath, t.LogoContentType })
            .FirstOrDefaultAsync(ct);
        if (logo?.LogoStoragePath is null || !fileStorage.Exists(logo.LogoStoragePath))
            throw new NotFoundException(nameof(Tenant), tenantId);

        return new ResourceStream(
            fileStorage.GetPhysicalPath(logo.LogoStoragePath),
            logo.LogoContentType ?? "image/png",
            "logo");
    }

    private static string? CleanTagline(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Length > MaxTaglineLength)
            throw new ConflictException(ValidationMessages.L(
                $"The tagline must be at most {MaxTaglineLength} characters.",
                $"يجب ألا يتجاوز الشعار النصي {MaxTaglineLength} حرفًا."));
        return trimmed;
    }

    private static ConflictException TooLargeOrEmpty() => new(ValidationMessages.L(
        "The logo is empty or exceeds the 2 MB limit.",
        "الشعار فارغ أو يتجاوز الحد الأقصى 2 ميجابايت."));

    private async Task<CenterBrandingDto> ToDtoAsync(Tenant tenant, CancellationToken ct)
    {
        string? dataUrl = null;
        // A row pointing at a file that is gone (restored database, cleared storage) simply
        // prints without a logo rather than failing every card sheet.
        if (tenant.LogoStoragePath is not null && fileStorage.Exists(tenant.LogoStoragePath))
        {
            await using var stream = fileStorage.OpenRead(tenant.LogoStoragePath);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            dataUrl = $"data:{tenant.LogoContentType ?? "image/png"};base64,{Convert.ToBase64String(buffer.ToArray())}";
        }

        return new CenterBrandingDto(
            tenant.Name, tenant.NameAr, dataUrl is not null, dataUrl,
            tenant.BrandAccentColor, tenant.BrandTagline, tenant.BrandTaglineAr);
    }

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstAsync(t => t.Id == tenantId, ct);
    }
}
