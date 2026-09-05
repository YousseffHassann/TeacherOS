using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Tenancy;
using Xunit;

namespace TeacherOS.UnitTests;

public class CenterBrandingServiceTests : IDisposable
{
    /// <summary>PNG signature plus the start of an IHDR chunk — enough for the magic-byte check.</summary>
    public static readonly byte[] PngBytes =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    private readonly TestDb _db;
    private readonly Tenant _tenant;
    private readonly FakeFileStorage _storage = new();
    private readonly CenterBrandingService _service;

    public CenterBrandingServiceTests()
    {
        _tenant = new Tenant { Name = "Nour Center", NameAr = "سنتر نور", Slug = "nour-center" };
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenant.Id });
        _db.Context.Tenants.Add(_tenant);
        _db.Context.SaveChanges();

        _service = new CenterBrandingService(
            _db.Repo<Tenant>(), new FakeCurrentUser { TenantId = _tenant.Id }, _storage, _db.UnitOfWork);
    }

    [Fact]
    public async Task Get_WithoutLogo_ReturnsNamesOnly()
    {
        var dto = await _service.GetAsync();

        Assert.Equal("Nour Center", dto.CenterName);
        Assert.Equal("سنتر نور", dto.CenterNameAr);
        Assert.False(dto.HasLogo);
        Assert.Null(dto.LogoDataUrl);
    }

    [Fact]
    public async Task UploadLogo_StoresFile_AndReturnsDataUrl()
    {
        var dto = await _service.UploadLogoAsync(Upload(PngBytes, "Logo.PNG"));

        Assert.True(dto.HasLogo);
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(PngBytes)}", dto.LogoDataUrl);

        var stored = Assert.Single(_storage.Files);
        Assert.StartsWith("center-logos/", stored.Key);
        Assert.EndsWith(".png", stored.Key);
        Assert.Equal(stored.Key, _tenant.LogoStoragePath);
        Assert.Equal("image/png", _tenant.LogoContentType);
    }

    [Fact]
    public async Task UploadLogo_ReplacesPrevious_AndDeletesOldFile()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "old.png"));
        var oldPath = _tenant.LogoStoragePath!;

        var dto = await _service.UploadLogoAsync(Upload(JpegBytes, "new.jpg"));

        Assert.Contains(oldPath, _storage.Deleted);
        Assert.Single(_storage.Files);
        Assert.Equal("image/jpeg", _tenant.LogoContentType);
        Assert.StartsWith("data:image/jpeg;base64,", dto.LogoDataUrl);
    }

    [Theory]
    [InlineData("logo.svg")]
    [InlineData("logo.gif")]
    [InlineData("logo")]
    public async Task UploadLogo_RejectsDisallowedTypes(string fileName)
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadLogoAsync(Upload(PngBytes, fileName)));
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadLogo_RejectsBytesThatAreNotTheDeclaredImage()
    {
        // A JPEG renamed to .png must never be stored (and later embedded) as image/png.
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadLogoAsync(Upload(JpegBytes, "fake.png")));

        Assert.Empty(_storage.Files);
        Assert.Null(_tenant.LogoStoragePath);
    }

    [Fact]
    public async Task UploadLogo_RejectsEmptyAndOversizeFiles()
    {
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadLogoAsync(Upload([], "empty.png")));

        var big = new byte[CenterBrandingService.MaxLogoBytes + 1];
        PngBytes.CopyTo(big, 0);
        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadLogoAsync(Upload(big, "big.png")));

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task RemoveLogo_ClearsRow_AndDeletesFile()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));
        var path = _tenant.LogoStoragePath!;

        var dto = await _service.RemoveLogoAsync();

        Assert.False(dto.HasLogo);
        Assert.Null(_tenant.LogoStoragePath);
        Assert.Null(_tenant.LogoContentType);
        Assert.Contains(path, _storage.Deleted);
    }

    [Fact]
    public async Task Get_WhenStoredFileIsGone_FallsBackToNoLogo()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));
        _storage.Files.Clear();

        var dto = await _service.GetAsync();

        Assert.False(dto.HasLogo);
        Assert.Null(dto.LogoDataUrl);
    }

    private static FileUpload Upload(byte[] bytes, string fileName) =>
        new(new MemoryStream(bytes), fileName, "application/octet-stream", bytes.Length);

    public void Dispose() => _db.Dispose();
}
