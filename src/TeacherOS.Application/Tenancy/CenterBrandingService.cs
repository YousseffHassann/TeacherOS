using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Tenancy;

/// <summary>
/// The center's identity as printed on student QR cards: its bilingual name plus the
/// teacher's own logo. The logo travels as a data: URL so the print sheet needs no second
/// (tokened) image request per card and prints exactly what the screen shows.
/// </summary>
public sealed record CenterBrandingDto(
    string CenterName,
    string? CenterNameAr,
    bool HasLogo,
    string? LogoDataUrl);

public interface ICenterBrandingService
{
    Task<CenterBrandingDto> GetAsync(CancellationToken ct = default);

    /// <summary>Stores a new logo (PNG/JPG/WebP, up to 2 MB) and discards the previous file.</summary>
    Task<CenterBrandingDto> UploadLogoAsync(FileUpload upload, CancellationToken ct = default);

    Task<CenterBrandingDto> RemoveLogoAsync(CancellationToken ct = default);
}

public sealed class CenterBrandingService(
    IRepository<Tenant> tenants,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    IUnitOfWork unitOfWork) : ICenterBrandingService
{
    public const long MaxLogoBytes = 2 * 1024 * 1024;
    private const string StorageCategory = "center-logos";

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

        return new CenterBrandingDto(tenant.Name, tenant.NameAr, dataUrl is not null, dataUrl);
    }

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstAsync(t => t.Id == tenantId, ct);
    }
}
