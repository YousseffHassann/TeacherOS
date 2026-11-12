using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Common;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Tenancy;
using Xunit;

namespace TeacherOS.UnitTests;

public class TenantAdminServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeEmailSender _email = new();
    private readonly TenantAdminService _service;
    private readonly Tenant _tenant;
    private readonly User _owner;

    public TenantAdminServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { BypassTenantScope = true });
        _tenant = new Tenant
        {
            Name = "New Center", Slug = "new-center",
            ApprovalStatus = TenantApprovalStatus.Pending
        };
        _owner = new User
        {
            TenantId = _tenant.Id, FirstName = "Owner", LastName = "One",
            Email = "owner@example.com", PasswordHash = "x", IsActive = false
        };
        _db.Context.AddRange(_tenant, _owner);
        _db.Context.SaveChanges();

        _service = new TenantAdminService(
            _db.Repo<Tenant>(), _db.Repo<User>(), _db.Repo<RefreshToken>(), _db.Repo<TeacherOS.Domain.Students.Student>(), _db.UnitOfWork, _clock, _email,
            Microsoft.Extensions.Options.Options.Create(new AppOptions()),
            Microsoft.Extensions.Options.Options.Create(new TeacherOS.Application.Billing.PlatformBillingOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TenantAdminService>.Instance);
    }

    [Fact]
    public async Task Approve_ActivatesOwner_AndEmailsThem()
    {
        await _service.ApproveAsync(_tenant.Id);

        var tenant = await _db.Context.Tenants.SingleAsync();
        Assert.Equal(TenantApprovalStatus.Approved, tenant.ApprovalStatus);
        Assert.NotNull(tenant.ApprovedAtUtc);
        Assert.True((await _db.Context.Users.SingleAsync()).IsActive);
        Assert.Equal("owner@example.com", Assert.Single(_email.Sent).To);

        // Approval starts the 30-day trial.
        Assert.Equal(_clock.UtcNow.AddDays(30), tenant.SubscribedUntilUtc);
    }

    [Fact]
    public async Task Approve_Twice_DoesNotResetTheSubscription()
    {
        await _service.ApproveAsync(_tenant.Id);
        var firstTrialEnd = (await _db.Context.Tenants.SingleAsync()).SubscribedUntilUtc;

        _clock.UtcNow = _clock.UtcNow.AddDays(10);
        await _service.ApproveAsync(_tenant.Id);

        Assert.Equal(firstTrialEnd, (await _db.Context.Tenants.SingleAsync()).SubscribedUntilUtc);
    }

    [Fact]
    public async Task Reject_KeepsOwnerInactive_AndApprovedCentersCannotBeRejected()
    {
        await _service.RejectAsync(_tenant.Id);
        Assert.Equal(TenantApprovalStatus.Rejected, (await _db.Context.Tenants.SingleAsync()).ApprovalStatus);
        Assert.False((await _db.Context.Users.SingleAsync()).IsActive);

        await _service.ApproveAsync(_tenant.Id); // an admin can still change their mind
        await Assert.ThrowsAsync<ConflictException>(() => _service.RejectAsync(_tenant.Id));
    }

    [Fact]
    public async Task List_FiltersByStatus_AndIncludesOwner()
    {
        var pending = Assert.Single(await _service.ListAsync(TenantApprovalStatus.Pending));
        Assert.Equal("New Center", pending.Name);
        Assert.Equal("owner@example.com", pending.OwnerEmail);
        Assert.True(pending.IsActive);
        Assert.Empty(await _service.ListAsync(TenantApprovalStatus.Approved));
    }

    [Fact]
    public async Task List_PricesEachCenterByItsBillableStudents()
    {
        _tenant.PricePerStudentEgp = 8;
        var other = new Tenant { Name = "Other", Slug = "other", ApprovalStatus = TenantApprovalStatus.Pending };
        TeacherOS.Domain.Students.Student Student(Guid tenantId, bool active = true) =>
            new() { TenantId = tenantId, FirstName = "S", LastName = "T", IsActive = active };
        _db.Context.AddRange(other,
            Student(_tenant.Id), Student(_tenant.Id), Student(_tenant.Id), Student(_tenant.Id, active: false),
            Student(other.Id));
        await _db.Context.SaveChangesAsync();

        var list = await _service.ListAsync(null);

        var mine = list.Single(t => t.Id == _tenant.Id);
        Assert.Equal(3, mine.BillableStudents);
        Assert.Equal(8, mine.PricePerStudent);
        Assert.Equal(24, mine.MonthlyPrice);

        var theirs = list.Single(t => t.Id == other.Id);
        Assert.Equal(1, theirs.BillableStudents);
        Assert.Equal(new TeacherOS.Application.Billing.PlatformBillingOptions().DefaultPricePerStudentEgp, theirs.PricePerStudent);
    }

    [Fact]
    public async Task Deactivate_SetsInactive_AndRevokesLiveSessions()
    {
        var token = new RefreshToken
        {
            UserId = _owner.Id, TokenHash = "hash-1",
            CreatedAtUtc = _clock.UtcNow, ExpiresAtUtc = _clock.UtcNow.AddDays(14)
        };
        _db.Context.Add(token);
        _db.Context.SaveChanges();

        await _service.DeactivateAsync(_tenant.Id);

        Assert.False((await _db.Context.Tenants.SingleAsync()).IsActive);
        Assert.NotNull((await _db.Context.Set<RefreshToken>().SingleAsync()).RevokedAtUtc);
    }

    [Fact]
    public async Task Reactivate_RestoresActive()
    {
        await _service.DeactivateAsync(_tenant.Id);
        await _service.ReactivateAsync(_tenant.Id);
        Assert.True((await _db.Context.Tenants.SingleAsync()).IsActive);
    }

    [Fact]
    public async Task SetWhatsAppGateway_FlagOnly_LeavesExistingLinksAlone()
    {
        _tenant.WhatsAppIdInstance = "wp-1";
        _tenant.WhatsAppApiToken = "tok";
        _tenant.NexusWaInstanceId = "nx-old";
        await _db.Context.SaveChangesAsync();

        await _service.SetWhatsAppGatewayAsync(_tenant.Id, TenantWhatsAppGateway.NexusWa);

        var tenant = await _db.Context.Tenants.SingleAsync();
        Assert.Equal(TenantWhatsAppGateway.NexusWa, tenant.WhatsAppGateway);
        Assert.Equal("nx-old", tenant.NexusWaInstanceId);
        Assert.Equal("wp-1", tenant.WhatsAppIdInstance);
        Assert.Equal("tok", tenant.WhatsAppApiToken);
    }

    [Fact]
    public async Task SetWhatsAppGateway_WithInstanceId_AttachesExistingNexusWaInstance()
    {
        await _service.SetWhatsAppGatewayAsync(_tenant.Id, TenantWhatsAppGateway.NexusWa, "  nx-42  ");

        var tenant = await _db.Context.Tenants.SingleAsync();
        Assert.Equal(TenantWhatsAppGateway.NexusWa, tenant.WhatsAppGateway);
        Assert.Equal("nx-42", tenant.NexusWaInstanceId);

        // Same flag, new instance: the instance still moves (not swallowed by the idempotent path).
        await _service.SetWhatsAppGatewayAsync(_tenant.Id, TenantWhatsAppGateway.NexusWa, "nx-43");
        Assert.Equal("nx-43", (await _db.Context.Tenants.SingleAsync()).NexusWaInstanceId);
    }

    [Fact]
    public async Task SetWhatsAppGateway_InstanceIdWithoutNexusWa_IsRejected()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SetWhatsAppGatewayAsync(_tenant.Id, TenantWhatsAppGateway.WaPilot, "nx-42"));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.SetWhatsAppGatewayAsync(_tenant.Id, null, "nx-42"));
        Assert.Null((await _db.Context.Tenants.SingleAsync()).WhatsAppGateway);
    }

    [Fact]
    public async Task SetProtectedLive_IsOffByDefault_AndShowsInTheList()
    {
        Assert.False((await _service.ListAsync(null)).Single().ProtectedLiveEnabled);

        await _service.SetProtectedLiveAsync(_tenant.Id, true);
        Assert.True((await _service.ListAsync(null)).Single().ProtectedLiveEnabled);

        await _service.SetProtectedLiveAsync(_tenant.Id, false);
        Assert.False((await _db.Context.Tenants.SingleAsync()).ProtectedLiveEnabled);
    }

    [Fact]
    public async Task SetProtectedLive_UnknownCenter_IsNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() => _service.SetProtectedLiveAsync(Guid.NewGuid(), true));

    public void Dispose() => _db.Dispose();
}
