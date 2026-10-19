using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Auth;
using Xunit;

namespace TeacherOS.UnitTests;

public class StudentRegistrationServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _currentUser;
    private readonly FakeTenantProvider _tenantProvider;
    private readonly FakeWhatsAppSender _whatsApp = new();
    private readonly FakeNotificationDispatcher _dispatcher = new();
    private readonly StudentRegistrationService _service;
    private readonly Tenant _tenant;
    private readonly Group _group;
    private readonly PaymentPlan _plan;
    private readonly PaymentPlan _perSessionPlan;
    private readonly User _teacher;
    private readonly Guid _tenantId;

    public StudentRegistrationServiceTests()
    {
        _tenant = new Tenant
        {
            Name = "Physics Academy", NameAr = "أكاديمية الفيزياء", Slug = "physics",
            IsActive = true, ApprovalStatus = TenantApprovalStatus.Approved
        };
        _tenantId = _tenant.Id;
        _tenantProvider = new FakeTenantProvider { TenantId = _tenantId };
        _db = new TestDb(_tenantProvider);
        _currentUser = new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher] };

        foreach (var role in RoleNames.All)
            _db.Context.Roles.Add(new Role { Name = role });
        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Mechanics" };
        _group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A", Capacity = 2 };
        _plan = new PaymentPlan { TenantId = _tenantId, Name = "Monthly", Amount = 200m };
        _perSessionPlan = new PaymentPlan
        {
            TenantId = _tenantId, Name = "Per session", Amount = 50m, BillingCycle = BillingCycle.PerSession
        };
        _teacher = new User
        {
            TenantId = _tenantId, FirstName = "Sara", LastName = "Ahmed",
            Email = "sara@physics.app", PasswordHash = "irrelevant"
        };
        _db.Context.AddRange(_tenant, subject, course, _group, _plan, _perSessionPlan, _teacher);
        _db.Context.SaveChanges();
        _db.Context.UserRoles.Add(new UserRole
        {
            UserId = _teacher.Id,
            RoleId = _db.Context.Roles.Single(r => r.Name == RoleNames.Teacher).Id
        });
        _db.Context.SaveChanges();

        _service = new StudentRegistrationService(
            _db.Repo<StudentRegistrationLink>(), _db.Repo<Student>(), _db.Repo<User>(),
            _db.Repo<Role>(), _db.Repo<UserRole>(), _db.Repo<TeacherOS.Domain.Parents.Parent>(),
            _db.Repo<TeacherOS.Domain.Parents.StudentParent>(), _db.Repo<Group>(),
            _db.Repo<GroupStudent>(), _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(),
            _db.Repo<Tenant>(),
            _db.Repo<TeacherOS.Domain.Notifications.Notification>(),
            _db.Repo<TeacherOS.Domain.Notifications.NotificationRecipient>(),
            _dispatcher, _db.UnitOfWork, _currentUser,
            new FakeExecutionContextOverride(_currentUser, _tenantProvider), _clock,
            new PasswordHasherService(), new FakeWhatsAppSenderResolver(_whatsApp),
            Options.Create(new AppOptions { PublicWebUrl = "https://app.test", DefaultPhoneCountryCode = "20" }),
            NullLogger<StudentRegistrationService>.Instance,
            new CreateRegistrationLinkRequestValidator(), new StudentSignupRequestValidator());
    }

    private Task<RegistrationLinkDto> CreateLinkAsync(
        string? grade = "Secondary 2", Guid? groupId = null, DateTime? expiresAtUtc = null,
        int? maxUses = null, bool autoApprove = false, bool onlineOnly = false, Guid? planId = null) =>
        _service.CreateLinkAsync(new CreateRegistrationLinkRequest(
            "Evening intake", grade, groupId, expiresAtUtc, maxUses, autoApprove, onlineOnly, planId));

    /// <summary>The join-page token, as the student's browser would extract it from the URL.</summary>
    private static string Token(RegistrationLinkDto link) => link.Url.Split('/')[^1];

    private static StudentSignupRequest Signup(
        string phone = "01012345678", string first = "Ali", string? parentName = "Mohamed Hassan") =>
        new(first, "Hassan", "علي", "حسن", "Secondary 2", phone, parentName, "01000000001", "StrongPass123");

    /// <summary>The public endpoints run with no principal at all.</summary>
    private void GoAnonymous()
    {
        _currentUser.TenantId = null;
        _currentUser.UserId = null;
        _currentUser.Roles = [];
        _tenantProvider.TenantId = null;
    }

    private void GoTeacher()
    {
        _currentUser.TenantId = _tenantId;
        _currentUser.UserId = _teacher.Id;
        _currentUser.Roles = [RoleNames.Teacher];
        _tenantProvider.TenantId = _tenantId;
    }

    [Fact]
    public async Task CreateLink_BuildsJoinUrl_AndResolvesGroupName()
    {
        var link = await CreateLinkAsync(groupId: _group.Id);

        Assert.StartsWith("https://app.test/join/", link.Url);
        Assert.Equal("Group A", link.GroupName);
        Assert.False(link.IsExpired);

        var all = await _service.GetLinksAsync();
        Assert.Single(all);
        Assert.Equal(link.Url, all[0].Url);
    }

    [Fact]
    public async Task SignUp_CreatesPendingStudent_WithLockedSelfChosenLogin()
    {
        var link = await CreateLinkAsync();
        GoAnonymous();

        var result = await _service.SignUpAsync(Token(link), Signup());

        Assert.Equal("alihassan1@physics.app", result.LoginEmail);
        Assert.Equal("Physics Academy", result.CenterName);

        GoTeacher();
        var student = await _db.Context.Students.SingleAsync();
        Assert.Equal(StudentRegistrationStatus.Pending, student.RegistrationStatus);
        Assert.Equal(_tenantId, student.TenantId);
        Assert.Equal("Secondary 2", student.GradeLevel);

        var user = await _db.Context.Users.SingleAsync(u => u.Email == result.LoginEmail);
        Assert.False(user.IsActive);           // locked until approval
        Assert.False(user.MustChangePassword); // the student chose this password

        // The guardian typed on the form became a linked primary contact.
        var parent = await _db.Context.Parents.SingleAsync();
        Assert.Equal("Mohamed", parent.FirstName);
        Assert.Equal("Hassan", parent.LastName);
        Assert.Single(_db.Context.StudentParents.Where(l => l.StudentId == student.Id));

        // The link counted the use and the staff got an in-app notification.
        Assert.Equal(1, (await _db.Context.StudentRegistrationLinks.SingleAsync()).UsesCount);
        var dispatched = Assert.Single(_dispatcher.Dispatched);
        Assert.Contains(_teacher.Id, dispatched.UserIds);
    }

    [Fact]
    public async Task SignUp_SavesParentContactAndRelationship()
    {
        var link = await CreateLinkAsync();
        GoAnonymous();
        await _service.SignUpAsync(Token(link), Signup() with
        {
            ParentEmail = " Parent@Example.com ",
            ParentRelationship = TeacherOS.Domain.Parents.RelationshipType.Father
        });

        GoTeacher();
        var parent = await _db.Context.Parents.SingleAsync();
        Assert.Equal("parent@example.com", parent.Email);
        Assert.Equal("01000000001", parent.PhoneNumber);
        Assert.Equal(_tenantId, parent.TenantId);
        var parentLink = await _db.Context.StudentParents.SingleAsync();
        Assert.Equal(parent.Id, parentLink.ParentId);
        Assert.Equal(TeacherOS.Domain.Parents.RelationshipType.Father, parentLink.RelationshipType);
        Assert.True(parentLink.IsPrimaryContact);
    }

    [Fact]
    public async Task SignUp_WithoutParentDetails_DoesNotCreateParent()
    {
        var link = await CreateLinkAsync();
        GoAnonymous();
        await _service.SignUpAsync(Token(link), Signup(parentName: null) with { ParentPhoneNumber = null });
        GoTeacher();
        Assert.Empty(_db.Context.Parents);
        Assert.Empty(_db.Context.StudentParents);
    }

    [Theory]
    [InlineData(null, "01000000001", null, 3)]
    [InlineData(" ", null, "parent@example.com", 3)]
    [InlineData("Parent", null, "invalid-email", 3)]
    [InlineData("Parent", null, null, 99)]
    public async Task SignUp_InvalidParentDetails_RejectsBeforeCreatingStudent(
        string? name, string? phone, string? email, int relationship)
    {
        var link = await CreateLinkAsync();
        GoAnonymous();
        await Assert.ThrowsAsync<ValidationException>(() => _service.SignUpAsync(Token(link), Signup() with
        {
            ParentName = name,
            ParentPhoneNumber = phone,
            ParentEmail = email,
            ParentRelationship = (TeacherOS.Domain.Parents.RelationshipType)relationship
        }));
        GoTeacher();
        Assert.Empty(_db.Context.Students);
        Assert.Empty(_db.Context.Parents);
    }

    [Fact]
    public async Task SignUp_AutoApproveLink_ActivatesAndEnrollsImmediately()
    {
        var link = await CreateLinkAsync(groupId: _group.Id, autoApprove: true);
        GoAnonymous();

        var result = await _service.SignUpAsync(Token(link), Signup());

        Assert.True(result.AutoApproved);

        GoTeacher();
        var student = await _db.Context.Students.SingleAsync();
        Assert.Equal(StudentRegistrationStatus.Approved, student.RegistrationStatus);
        Assert.True((await _db.Context.Users.SingleAsync(u => u.Email == result.LoginEmail)).IsActive);
        var enrollment = Assert.Single(_db.Context.GroupStudents);
        Assert.Equal(_group.Id, enrollment.GroupId);
        Assert.Empty(await _service.GetPendingAsync());
        // Staff still get notified, and the student gets the "you can sign in now" WhatsApp.
        Assert.Single(_dispatcher.Dispatched);
        Assert.Single(_whatsApp.Sent);
    }

    [Fact]
    public async Task SignUp_SamePhone_AgainstAutoApprovedSignup_Conflicts()
    {
        var link = await CreateLinkAsync(autoApprove: true);
        GoAnonymous();

        await _service.SignUpAsync(Token(link), Signup(phone: "01012345678"));
        // Without the guard extending past Pending rows, a double-submit through an
        // auto-approve link would mint a second live account.
        await Assert.ThrowsAsync<ConflictException>(
            () => _service.SignUpAsync(Token(link), Signup(phone: "01012345678", first: "Omar")));
    }

    [Fact]
    public async Task SignUp_PresetGrade_OverridesWhateverTheFormSent()
    {
        var link = await CreateLinkAsync(grade: "Primary 3");
        GoAnonymous();

        await _service.SignUpAsync(Token(link), Signup());

        GoTeacher();
        Assert.Equal("Primary 3", (await _db.Context.Students.SingleAsync()).GradeLevel);
    }

    [Fact]
    public async Task SignUp_RevokedLink_IsNotFound()
    {
        var link = await CreateLinkAsync();
        await _service.RevokeLinkAsync(link.Id);
        GoAnonymous();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.SignUpAsync(Token(link), Signup()));
    }

    [Fact]
    public async Task SignUp_ExpiredLink_IsNotFound()
    {
        var link = await CreateLinkAsync(expiresAtUtc: _clock.UtcNow.AddMinutes(-1));
        GoAnonymous();

        await Assert.ThrowsAsync<NotFoundException>(() => _service.SignUpAsync(Token(link), Signup()));
    }

    [Fact]
    public async Task SignUp_MaxUsesReached_Conflicts()
    {
        var link = await CreateLinkAsync(maxUses: 1);
        GoAnonymous();

        await _service.SignUpAsync(Token(link), Signup());
        await Assert.ThrowsAsync<ConflictException>(
            () => _service.SignUpAsync(Token(link), Signup(phone: "01098765432", first: "Omar")));
    }

    [Fact]
    public async Task SignUp_SamePhoneAlreadyPending_Conflicts_AcrossFormats()
    {
        var link = await CreateLinkAsync();
        GoAnonymous();

        await _service.SignUpAsync(Token(link), Signup(phone: "01012345678"));
        // Same number in international format must be recognized as the same student.
        await Assert.ThrowsAsync<ConflictException>(
            () => _service.SignUpAsync(Token(link), Signup(phone: "+20 101 234 5678", first: "Omar")));
    }

    [Fact]
    public async Task SignUp_TenantAtStudentCap_Conflicts()
    {
        _tenant.MaxStudents = 0;
        await _db.Context.SaveChangesAsync();
        var link = await CreateLinkAsync();
        GoAnonymous();

        await Assert.ThrowsAsync<ConflictException>(() => _service.SignUpAsync(Token(link), Signup()));
    }

    [Fact]
    public async Task Approve_UnlocksLogin_AndEnrollsIntoPresetGroup()
    {
        var link = await CreateLinkAsync(groupId: _group.Id);
        GoAnonymous();
        var signup = await _service.SignUpAsync(Token(link), Signup());
        GoTeacher();

        var pending = await _service.GetPendingAsync();
        var row = Assert.Single(pending);
        Assert.Equal(signup.LoginEmail, row.LoginEmail);
        Assert.Equal("Group A", row.GroupName);

        var result = await _service.ApproveAsync(row.StudentId);

        Assert.True(result.EnrolledInGroup);
        Assert.Equal(StudentRegistrationStatus.Approved, (await _db.Context.Students.SingleAsync()).RegistrationStatus);
        Assert.True((await _db.Context.Users.SingleAsync(u => u.Email == signup.LoginEmail)).IsActive);
        var enrollment = Assert.Single(_db.Context.GroupStudents);
        Assert.Equal(_group.Id, enrollment.GroupId);
        // Best-effort "you can sign in now" WhatsApp to the student's phone.
        Assert.Single(_whatsApp.Sent);
        Assert.Empty(await _service.GetPendingAsync());
    }

    [Fact]
    public async Task Approve_FullGroup_StillApproves_WithoutEnrollment()
    {
        _group.Capacity = 0;
        await _db.Context.SaveChangesAsync();
        var link = await CreateLinkAsync(groupId: _group.Id);
        GoAnonymous();
        await _service.SignUpAsync(Token(link), Signup());
        GoTeacher();

        var row = Assert.Single(await _service.GetPendingAsync());
        var result = await _service.ApproveAsync(row.StudentId);

        Assert.False(result.EnrolledInGroup);
        Assert.Equal(StudentRegistrationStatus.Approved, (await _db.Context.Students.SingleAsync()).RegistrationStatus);
        Assert.Empty(_db.Context.GroupStudents);
    }

    [Fact]
    public async Task CreateLink_OnlineOnly_RequiresGroupAndPlan()
    {
        // An online-only student sees lessons only via a group and unlocks them only by
        // paying a plan — a link missing either would mint approved-but-stuck students.
        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateLinkAsync(onlineOnly: true));
        Assert.Contains(ex.Errors, e => e.PropertyName == nameof(CreateRegistrationLinkRequest.GroupId));
        Assert.Contains(ex.Errors, e => e.PropertyName == nameof(CreateRegistrationLinkRequest.PaymentPlanId));

        await Assert.ThrowsAsync<ValidationException>(
            () => CreateLinkAsync(onlineOnly: true, groupId: _group.Id));
        await Assert.ThrowsAsync<ValidationException>(
            () => CreateLinkAsync(onlineOnly: true, planId: _plan.Id));

        // A center link keeps both optional.
        var center = await CreateLinkAsync();
        Assert.False(center.IsOnlineOnly);
        Assert.Null(center.PlanName);
    }

    [Fact]
    public async Task CreateLink_OnlineOnly_RejectsPerSessionPlan()
    {
        // Online-only students never attend, so a per-session plan would never bill them.
        await Assert.ThrowsAsync<ConflictException>(
            () => CreateLinkAsync(onlineOnly: true, groupId: _group.Id, planId: _perSessionPlan.Id));
        // The same plan is fine on a center link.
        var link = await CreateLinkAsync(groupId: _group.Id, planId: _perSessionPlan.Id);
        Assert.Equal("Per session", link.PlanName);
    }

    [Fact]
    public async Task SignUp_OnlineOnlyLink_MintsOnlineOnlyStudent_ApprovalEnrollsAndSubscribes()
    {
        var link = await CreateLinkAsync(groupId: _group.Id, onlineOnly: true, planId: _plan.Id);
        Assert.True(link.IsOnlineOnly);
        Assert.Equal("Monthly", link.PlanName);
        GoAnonymous();

        // The join page learns the mode so it can tell the student up front.
        Assert.True((await _service.GetLinkInfoAsync(Token(link))).IsOnlineOnly);
        await _service.SignUpAsync(Token(link), Signup());

        GoTeacher();
        var student = await _db.Context.Students.SingleAsync();
        Assert.True(student.IsOnlineOnly);
        Assert.Empty(_db.Context.StudentSubscriptions); // nothing billed while still pending

        var row = Assert.Single(await _service.GetPendingAsync());
        Assert.True(row.IsOnlineOnly);
        Assert.Equal("Monthly", row.PlanName);

        var result = await _service.ApproveAsync(row.StudentId);

        Assert.True(result.EnrolledInGroup);
        Assert.True(result.SubscribedToPlan);
        var subscription = Assert.Single(_db.Context.StudentSubscriptions);
        Assert.Equal(_plan.Id, subscription.PaymentPlanId);
        Assert.Equal(student.Id, subscription.StudentId);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(_clock.UtcNow, subscription.StartDateUtc);
        Assert.Null(subscription.GroupId); // time-based plan: no per-session group scope
    }

    [Fact]
    public async Task SignUp_OnlineOnlyAutoApproveLink_EnrollsAndSubscribesImmediately()
    {
        var link = await CreateLinkAsync(groupId: _group.Id, onlineOnly: true, planId: _plan.Id, autoApprove: true);
        GoAnonymous();

        await _service.SignUpAsync(Token(link), Signup());

        GoTeacher();
        var student = await _db.Context.Students.SingleAsync();
        Assert.True(student.IsOnlineOnly);
        Assert.Equal(StudentRegistrationStatus.Approved, student.RegistrationStatus);
        Assert.Equal(_group.Id, Assert.Single(_db.Context.GroupStudents).GroupId);
        Assert.Equal(_plan.Id, Assert.Single(_db.Context.StudentSubscriptions).PaymentPlanId);
    }

    [Fact]
    public async Task Approve_PresetPlanDeleted_StillApproves_WithoutSubscription()
    {
        var link = await CreateLinkAsync(groupId: _group.Id, planId: _plan.Id);
        GoAnonymous();
        await _service.SignUpAsync(Token(link), Signup());
        GoTeacher();
        _db.Context.PaymentPlans.Remove(_plan);
        await _db.Context.SaveChangesAsync();

        var row = Assert.Single(await _service.GetPendingAsync());
        var result = await _service.ApproveAsync(row.StudentId);

        Assert.True(result.EnrolledInGroup);
        Assert.False(result.SubscribedToPlan);
        Assert.Equal(StudentRegistrationStatus.Approved, (await _db.Context.Students.SingleAsync()).RegistrationStatus);
        Assert.Empty(_db.Context.StudentSubscriptions);
    }

    [Fact]
    public async Task Approve_NonPendingStudent_Conflicts()
    {
        var student = new Student
        {
            TenantId = _tenantId, FirstName = "Omar", LastName = "Ali",
            EnrollmentDateUtc = _clock.UtcNow // teacher-created → Approved by default
        };
        _db.Context.Students.Add(student);
        await _db.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() => _service.ApproveAsync(student.Id));
    }

    [Fact]
    public async Task Reject_RemovesStudentAndLogin()
    {
        var link = await CreateLinkAsync();
        GoAnonymous();
        var signup = await _service.SignUpAsync(Token(link), Signup());
        GoTeacher();

        var row = Assert.Single(await _service.GetPendingAsync());
        await _service.RejectAsync(row.StudentId);

        // In production the interceptor converts these removals to soft deletes; either way
        // the student and the login are gone from every query.
        Assert.Empty(_db.Context.Students);
        Assert.Empty(_db.Context.Users.Where(u => u.Email == signup.LoginEmail));
        Assert.Empty(await _service.GetPendingAsync());
    }

    public void Dispose() => _db.Dispose();
}
