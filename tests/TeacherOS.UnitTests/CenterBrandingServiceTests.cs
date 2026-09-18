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
    private readonly FakeStreamTokenService _tokens = new();
    private readonly CenterBrandingService _service;

    public CenterBrandingServiceTests()
    {
        _tenant = new Tenant { Name = "Nour Center", NameAr = "سنتر نور", Slug = "nour-center" };
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenant.Id });
        _db.Context.Tenants.Add(_tenant);
        _db.Context.SaveChanges();

        var user = new FakeCurrentUser { TenantId = _tenant.Id };
        _service = new CenterBrandingService(
            _db.Repo<Tenant>(), user, _storage, _tokens, TestImageUrls.Create(_tokens, user), _db.UnitOfWork);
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

    // --- Portal identity: accent colour + tagline ---

    [Fact]
    public async Task UpdateIdentity_StoresNormalizedColour_AndTrimmedTaglines()
    {
        var dto = await _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest(
            " #A1B2C3 ", "  Physics for Thanawya Amma  ", "   "));

        Assert.Equal("#a1b2c3", dto.AccentColor);
        Assert.Equal("Physics for Thanawya Amma", dto.Tagline);
        Assert.Null(dto.TaglineAr); // blank hides the line rather than storing whitespace
        Assert.Equal("#a1b2c3", _tenant.BrandAccentColor);
    }

    [Fact]
    public async Task UpdateIdentity_BlankColour_RestoresDefault()
    {
        await _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest("#123456", "x", "y"));

        var dto = await _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest("", null, null));

        Assert.Null(dto.AccentColor);
        Assert.Null(dto.Tagline);
        Assert.Null(_tenant.BrandAccentColor);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#abc")]
    [InlineData("#12345g")]
    [InlineData("2757c7")]
    public async Task UpdateIdentity_RejectsInvalidColours(string colour)
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest(colour, null, null)));
        Assert.Null(_tenant.BrandAccentColor);
    }

    [Fact]
    public async Task UpdateIdentity_RejectsOverlongTagline()
    {
        var tooLong = new string('x', CenterBrandingService.MaxTaglineLength + 1);
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest(null, tooLong, null)));
    }

    [Fact]
    public async Task Get_CarriesIdentity_ForTheSettingsPage()
    {
        await _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest("#ff8800", "Tag", "شعار"));

        var dto = await _service.GetAsync();

        Assert.Equal("#ff8800", dto.AccentColor);
        Assert.Equal("Tag", dto.Tagline);
        Assert.Equal("شعار", dto.TaglineAr);
    }

    // --- Portal branding: what the student and parent shells wear ---

    [Fact]
    public async Task GetPortal_WithoutLogo_HasNoUrl_ButCarriesNamesAndIdentity()
    {
        await _service.UpdateIdentityAsync(new UpdateCenterIdentityRequest("#ff8800", "Tag", null));

        var portal = await _service.GetPortalAsync();

        Assert.Equal("Nour Center", portal.CenterName);
        Assert.Equal("سنتر نور", portal.CenterNameAr);
        Assert.Equal("SoloTeacher", portal.TenantType);
        Assert.False(portal.HasLogo);
        Assert.Null(portal.LogoUrl);
        Assert.Equal("#ff8800", portal.AccentColor);
        Assert.Equal("Tag", portal.Tagline);
    }

    [Fact]
    public async Task GetPortal_WithLogo_ReturnsSignedImgUrl_BoundToTheTenant()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));

        var portal = await _service.GetPortalAsync();

        Assert.True(portal.HasLogo);
        Assert.StartsWith($"/api/v1/portal/branding/{_tenant.Id}/logo?token=tok-{_tenant.Id:N}&v=", portal.LogoUrl);
        var issued = Assert.Single(_tokens.IssuedUntil);
        Assert.Equal(_tenant.Id, issued.ResourceId);
    }

    [Fact]
    public async Task GetPortal_WhenStoredFileIsGone_FallsBackToNoLogo()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));
        _storage.Files.Clear();

        var portal = await _service.GetPortalAsync();

        Assert.False(portal.HasLogo);
        Assert.Null(portal.LogoUrl);
    }

    [Fact]
    public async Task OpenLogo_WithValidToken_ServesTheStoredFile()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));

        var stream = await _service.OpenLogoAsync(_tenant.Id, $"tok-{_tenant.Id:N}");

        Assert.Equal("image/png", stream.ContentType);
        Assert.EndsWith(_tenant.LogoStoragePath!, stream.PhysicalPath);
    }

    [Fact]
    public async Task OpenLogo_WithWrongToken_IsRejected()
    {
        await _service.UploadLogoAsync(Upload(PngBytes, "logo.png"));

        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _service.OpenLogoAsync(_tenant.Id, $"tok-{Guid.NewGuid():N}"));
    }

    [Fact]
    public async Task OpenLogo_WithoutLogo_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.OpenLogoAsync(_tenant.Id, $"tok-{_tenant.Id:N}"));
    }

    private static FileUpload Upload(byte[] bytes, string fileName) =>
        new(new MemoryStream(bytes), fileName, "application/octet-stream", bytes.Length);

    public void Dispose() => _db.Dispose();
}
