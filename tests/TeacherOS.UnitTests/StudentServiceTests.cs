using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Auth;
using Xunit;

namespace TeacherOS.UnitTests;

public class StudentServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeWhatsAppSender _whatsApp = new();
    private readonly StudentService _service;
    private readonly Guid _tenantId;

    public StudentServiceTests()
    {
        var tenant = new Tenant { Name = "Nour Center", Slug = "nour-center" };
        _tenantId = tenant.Id;
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _db.Context.Tenants.Add(tenant);
        _db.Context.Set<Role>().Add(new Role { Name = RoleNames.Student });
        _db.Context.SaveChanges();

        _service = new StudentService(
            _db.Repo<Student>(), _db.Repo<User>(), _db.Repo<Role>(), _db.Repo<UserRole>(),
            _db.Repo<Parent>(), _db.Repo<StudentParent>(), _db.Repo<Tenant>(),
            _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new PasswordHasherService(), _whatsApp,
            Options.Create(new AppOptions { PublicWebUrl = "https://app.test", DefaultPhoneCountryCode = "20" }),
            NullLogger<StudentService>.Instance,
            new CreateStudentRequestValidator(), new UpdateStudentRequestValidator());
    }

    private static CreateStudentRequest Payload(
        string first = "Youssef", string last = "Hassan", string? phone = "01012345678",
        IReadOnlyList<CreateStudentParentLink>? parents = null) =>
        new(first, last, "يوسف", "حسن", "Grade 10", phone, null, "Male", null, null, parents);

    [Fact]
    public async Task Create_AutoProvisionsLogin_UnderCenterDomain_MustChangePassword()
    {
        var result = await _service.CreateAsync(Payload());

        Assert.Equal("youssefhassan1@nour-center.teacheros.app", result.LoginEmail);
        Assert.False(string.IsNullOrWhiteSpace(result.TemporaryPassword));
        Assert.True(result.CredentialsSentWhatsApp);

        var user = await _db.Context.Users.SingleAsync();
        Assert.Equal(result.LoginEmail, user.Email);
        Assert.True(user.MustChangePassword);
        Assert.Equal(_tenantId, user.TenantId);

        var student = await _db.Context.Students.SingleAsync();
        Assert.Equal(user.Id, student.UserId);
        Assert.Equal("يوسف", student.FirstNameAr);

        // Password is hashed, never stored in the clear, but verifies against the temp password.
        Assert.NotEqual(result.TemporaryPassword, user.PasswordHash);
        Assert.True(new PasswordHasherService().Verify(user.PasswordHash, result.TemporaryPassword!));

        // The Student role was assigned.
        Assert.True(await _db.Context.Set<UserRole>().AnyAsync(ur => ur.UserId == user.Id));

        // WhatsApp credential message carries the email + password.
        var msg = Assert.Single(_whatsApp.Sent);
        Assert.Contains(result.LoginEmail!, msg.Text);
        Assert.Contains(result.TemporaryPassword!, msg.Text);
    }

    [Fact]
    public async Task Create_GeneratesSequentialEmails_OnNameCollision()
    {
        var first = await _service.CreateAsync(Payload());
        var second = await _service.CreateAsync(Payload());

        Assert.Equal("youssefhassan1@nour-center.teacheros.app", first.LoginEmail);
        Assert.Equal("youssefhassan2@nour-center.teacheros.app", second.LoginEmail);
    }

    [Fact]
    public async Task Create_WithoutPhone_StillCreatesLogin_ButSkipsWhatsApp()
    {
        var result = await _service.CreateAsync(Payload(phone: null));

        Assert.False(result.CredentialsSentWhatsApp);
        Assert.Empty(_whatsApp.Sent);
        Assert.False(string.IsNullOrWhiteSpace(result.LoginEmail));
        Assert.Equal(1, await _db.Context.Users.CountAsync());
    }

    [Fact]
    public async Task Create_LinksExistingParent_AndCreatesInlineParent()
    {
        var existing = new Parent { TenantId = _tenantId, FirstName = "Existing", LastName = "Parent" };
        _db.Context.Set<Parent>().Add(existing);
        await _db.Context.SaveChangesAsync();

        var result = await _service.CreateAsync(Payload(parents:
        [
            new CreateStudentParentLink(existing.Id, null, null, null, null, RelationshipType.Father, true),
            new CreateStudentParentLink(null, "New", "Mom", "01099999999", null, RelationshipType.Mother, false),
        ]));

        var links = await _db.Context.Set<StudentParent>()
            .Where(l => l.StudentId == result.Student.Id).ToListAsync();
        Assert.Equal(2, links.Count);
        Assert.Contains(links, l => l.ParentId == existing.Id && l.RelationshipType == RelationshipType.Father && l.IsPrimaryContact);
        Assert.True(await _db.Context.Set<Parent>().AnyAsync(p => p.FirstName == "New" && p.LastName == "Mom"));
    }

    [Fact]
    public async Task Create_RejectsLatinLettersInArabicName()
    {
        var request = Payload() with { FirstNameAr = "Youssef" };
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.CreateAsync(request));
    }

    [Fact]
    public async Task Create_RejectsArabicLettersInEnglishName()
    {
        var request = Payload() with { LastName = "حسن" };
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.CreateAsync(request));
    }

    [Fact]
    public async Task Create_AllowsCompoundNamesWithSpacesAndHyphens()
    {
        var request = Payload(first: "Abdel-Rahman", last: "El Sayed") with { FirstNameAr = "عبد الرحمن", LastNameAr = "السيد" };
        var result = await _service.CreateAsync(request);
        Assert.NotNull(result.Student);
    }

    [Fact]
    public async Task Create_IgnoresDuplicateParentLinkInSameRequest()
    {
        var existing = new Parent { TenantId = _tenantId, FirstName = "Dup", LastName = "Parent" };
        _db.Context.Set<Parent>().Add(existing);
        await _db.Context.SaveChangesAsync();

        var result = await _service.CreateAsync(Payload(parents:
        [
            new CreateStudentParentLink(existing.Id, null, null, null, null, RelationshipType.Father, false),
            new CreateStudentParentLink(existing.Id, null, null, null, null, RelationshipType.Guardian, false),
        ]));

        var links = await _db.Context.Set<StudentParent>()
            .Where(l => l.StudentId == result.Student.Id).ToListAsync();
        Assert.Single(links);
    }

    public void Dispose() => _db.Dispose();
}
