using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Portal;

// --- Parent portal accounts (teacher-side management) ---

public interface IParentPortalService
{
    Task<PortalAccountDto> CreateAccountAsync(Guid parentId, CreatePortalAccountRequest request, CancellationToken ct = default);
    Task<PortalAccountDto> GetAccountStatusAsync(Guid parentId, CancellationToken ct = default);
}

public sealed class ParentPortalService(
    IRepository<Parent> parents,
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<Tenant> tenants,
    IUnitOfWork unitOfWork,
    IPasswordHasherService passwordHasher,
    IWhatsAppSender whatsApp,
    IOptions<AppOptions> appOptions,
    ILogger<ParentPortalService> logger,
    IValidator<CreatePortalAccountRequest> validator) : IParentPortalService
{
    public async Task<PortalAccountDto> CreateAccountAsync(
        Guid parentId, CreatePortalAccountRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);

        var parent = await parents.GetByIdAsync(parentId, ct)
            ?? throw new NotFoundException(nameof(Parent), parentId);
        if (parent.UserId is not null)
            throw new ConflictException(ValidationMessages.L("This parent already has a portal account.", "لدى ولي الأمر حساب بوابة بالفعل."));

        var email = request.Email.Trim().ToLowerInvariant();
        if (await users.Query().AnyAsync(u => u.Email == email, ct))
            throw new ConflictException(ValidationMessages.L("An account with this email already exists.", "يوجد حساب بهذا البريد الإلكتروني بالفعل."));

        var user = new User
        {
            TenantId = parent.TenantId,
            FirstName = parent.FirstName,
            LastName = parent.LastName,
            Email = email,
            PasswordHash = passwordHasher.Hash(request.Password)
        };
        await users.AddAsync(user, ct);

        var parentRole = await roles.Query().FirstAsync(r => r.Name == RoleNames.Parent, ct);
        await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = parentRole.Id }, ct);

        parent.UserId = user.Id;
        await unitOfWork.SaveChangesAsync(ct);

        // Best-effort: WhatsApp the parent their login. The plaintext password is only
        // available here (never stored), so this is the one chance to send it. A failed
        // or unconfigured send must never fail the account creation.
        await SendCredentialsViaWhatsAppAsync(parent, email, request.Password, ct);

        return new PortalAccountDto(parent.Id, email, true);
    }

    /// <summary>
    /// Sends the just-created parent their portal login (username + password) over WhatsApp.
    /// Recipient number comes from the parent profile; the center's own Green-API instance
    /// wins, with the server-level instance as a fallback (mirrors the notification dispatcher).
    /// The actual send is detached so a slow gateway never delays the HTTP response.
    /// </summary>
    private async Task SendCredentialsViaWhatsAppAsync(
        Parent parent, string email, string password, CancellationToken ct)
    {
        try
        {
            var countryCode = appOptions.Value.DefaultPhoneCountryCode;
            var digits = WhatsAppLink.TryNormalize(parent.PhoneNumber, countryCode);
            if (digits is null)
            {
                logger.LogInformation(
                    "Parent {ParentId} has no usable phone number; skipping WhatsApp portal credentials", parent.Id);
                return;
            }

            var tenant = await tenants.Query()
                .Where(t => t.Id == parent.TenantId)
                .Select(t => new { t.Name, t.WhatsAppIdInstance, t.WhatsAppApiToken })
                .FirstOrDefaultAsync(ct);

            var hasTenantInstance = !string.IsNullOrWhiteSpace(tenant?.WhatsAppIdInstance)
                && !string.IsNullOrWhiteSpace(tenant?.WhatsAppApiToken);
            if (!hasTenantInstance && !whatsApp.IsConfigured)
            {
                logger.LogInformation(
                    "WhatsApp is not configured for tenant {TenantId}; skipping portal credentials for parent {ParentId}",
                    parent.TenantId, parent.Id);
                return;
            }

            var centerName = string.IsNullOrWhiteSpace(tenant?.Name) ? "TeacherOS" : tenant!.Name;
            var loginUrl = appOptions.Value.PublicWebUrl;
            var text =
                $"مرحبًا {parent.FirstName}، تم إنشاء حساب ولي الأمر الخاص بك في {centerName}.\n" +
                $"رابط الدخول: {loginUrl}\n" +
                $"اسم المستخدم: {email}\n" +
                $"كلمة المرور: {password}\n\n" +
                $"Hello {parent.FirstName}, your parent portal account at {centerName} is ready.\n" +
                $"Login: {loginUrl}\n" +
                $"Username: {email}\n" +
                $"Password: {password}";

            var idInstance = hasTenantInstance ? tenant!.WhatsAppIdInstance : null;
            var apiToken = hasTenantInstance ? tenant!.WhatsAppApiToken : null;
            var parentId = parent.Id;

            // Detached from the request: only captured values (and the singleton sender) cross
            // the boundary, and the request's token must not cancel a send that outlives it.
            _ = Task.Run(async () =>
            {
                var ok = idInstance is not null
                    ? await whatsApp.SendAsync(idInstance, apiToken!, digits, text, CancellationToken.None)
                    : await whatsApp.SendAsync(digits, text, CancellationToken.None);
                logger.LogInformation(
                    "Portal credentials WhatsApp to parent {ParentId}: {Result}", parentId, ok ? "sent" : "failed");
            }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Failed to dispatch portal-credentials WhatsApp for parent {ParentId}; account creation is unaffected",
                parent.Id);
        }
    }

    public async Task<PortalAccountDto> GetAccountStatusAsync(Guid parentId, CancellationToken ct = default)
    {
        var parent = await parents.GetByIdAsync(parentId, ct)
            ?? throw new NotFoundException(nameof(Parent), parentId);
        if (parent.UserId is null)
            return new PortalAccountDto(parent.Id, "", false);

        var email = await users.Query()
            .Where(u => u.Id == parent.UserId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct);
        return new PortalAccountDto(parent.Id, email ?? "", email is not null);
    }
}

// --- Parent portal queries (parent-side reads) ---

public sealed record ChildOverviewDto(
    Guid StudentId,
    string FullName,
    string? FullNameAr,
    string? GradeLevel,
    StudentAttendanceSummaryDto Attendance,
    int MissingAssignments,
    decimal? AverageGradePercent,
    IReadOnlyList<GradeEntryDto> LatestGrades,
    int OverduePayments,
    decimal OutstandingBalance,
    bool CanPayOnline);

public sealed record ParentDashboardDto(string ParentName, IReadOnlyList<ChildOverviewDto> Children);

public interface IParentPortalQueries
{
    Task<ParentDashboardDto> GetDashboardAsync(CancellationToken ct = default);
}

/// <summary>
/// Parent portal reads. Children are resolved strictly through StudentParent links of
/// the caller's own parent profile — a parent can never query an arbitrary student id.
/// </summary>
public sealed class ParentPortalQueries(
    IRepository<Parent> parents,
    IRepository<StudentParent> links,
    IRepository<Student> students,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<GroupStudent> enrollments,
    IAttendanceService attendanceService,
    IGradeService gradeService,
    IPaymentService paymentService,
    IPaymobConfigService paymobConfig,
    ICurrentUser currentUser) : IParentPortalQueries
{
    public async Task<ParentDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var canPayOnline = await paymobConfig.IsConfiguredAsync(ct);
        var parent = await parents.Query()
            .FirstOrDefaultAsync(p => p.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No parent profile is linked to this account.", "لا يوجد ملف ولي أمر مرتبط بهذا الحساب."));

        var childIds = await links.Query()
            .Where(l => l.ParentId == parent.Id)
            .Select(l => l.StudentId)
            .ToListAsync(ct);

        var children = new List<ChildOverviewDto>();
        foreach (var studentId in childIds)
        {
            var student = await students.GetByIdAsync(studentId, ct);
            if (student is null) continue;

            var attendance = await attendanceService.GetStudentSummaryAsync(studentId, ct);
            var grades = await gradeService.GetStudentSummaryAsync(studentId, ct);
            var missing = await CountMissingAssignmentsAsync(studentId, ct);
            var payments = await paymentService.GetStudentStatusAsync(studentId, ct);

            children.Add(new ChildOverviewDto(
                student.Id, student.FullName, student.FullNameAr, student.GradeLevel,
                attendance, missing, grades.AveragePercent,
                grades.Entries.Take(5).ToList(),
                OverduePayments: payments.Subscriptions.Count(s => s.Balance > 0),
                OutstandingBalance: payments.Balance,
                CanPayOnline: canPayOnline));
        }

        return new ParentDashboardDto(parent.FullName, children);
    }

    private async Task<int> CountMissingAssignmentsAsync(Guid studentId, CancellationToken ct)
    {
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        var groupIds = scope.Select(s => s.GroupId).ToHashSet();
        var courseIds = scope.Select(s => s.CourseId).ToHashSet();

        var targeted = await assignments.Query()
            .Where(a => a.Status == AssessmentStatus.Published &&
                (a.GroupId == null ? courseIds.Contains(a.CourseId) : groupIds.Contains(a.GroupId.Value)))
            .Select(a => a.Id)
            .ToListAsync(ct);

        var submitted = await submissions.Query()
            .Where(s => s.StudentId == studentId && targeted.Contains(s.AssignmentId))
            .Select(s => s.AssignmentId)
            .ToListAsync(ct);

        return targeted.Except(submitted).Count();
    }
}
