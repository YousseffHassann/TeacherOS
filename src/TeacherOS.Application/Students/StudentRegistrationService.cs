using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Students;

public interface IStudentRegistrationService
{
    // Teacher-facing (tenant scope from the JWT).
    Task<RegistrationLinkDto> CreateLinkAsync(CreateRegistrationLinkRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<RegistrationLinkDto>> GetLinksAsync(CancellationToken ct = default);
    Task<RegistrationLinkDto> RevokeLinkAsync(Guid linkId, CancellationToken ct = default);
    Task<IReadOnlyList<PendingSignupDto>> GetPendingAsync(CancellationToken ct = default);
    /// <summary>Unlocks the student login and the parent login (fresh temporary password, sent on
    /// WhatsApp), assigns the center's next student code, enrolls into the link's preset group
    /// when it still has room, and subscribes to the link's preset payment plan when it has one.</summary>
    Task<ApproveSignupResultDto> ApproveAsync(Guid studentId, CancellationToken ct = default);
    /// <summary>Marks the signup Rejected and soft-deletes the student + login, and the parent
    /// + login the signup created.</summary>
    Task RejectAsync(Guid studentId, CancellationToken ct = default);

    // Public (anonymous; the tenant is resolved from the link token).
    Task<RegistrationLinkInfoDto> GetLinkInfoAsync(string token, CancellationToken ct = default);
    Task<SignupResultDto> SignUpAsync(string token, StudentSignupRequest request, CancellationToken ct = default);
}

/// <summary>
/// Student self-signup via a shareable link. The public half runs with no principal, so it
/// resolves the tenant from the token (bypassing the tenant filter for that single lookup)
/// and then establishes the scope through <see cref="IExecutionContextOverride"/> — every
/// later query behaves exactly as it does for an authenticated caller of that tenant.
/// Signups create a real Student + locked User (IsActive = false) and a locked login for the
/// parent named on the form; the teacher approves or rejects from the registration page.
/// </summary>
public sealed class StudentRegistrationService(
    IRepository<StudentRegistrationLink> links,
    IRepository<Student> students,
    IRepository<StudentCodeSequence> codeSequences,
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<Parent> parents,
    IRepository<StudentParent> parentLinks,
    IRepository<Group> groups,
    IRepository<GroupStudent> groupStudents,
    IRepository<PaymentPlan> plans,
    IRepository<StudentSubscription> subscriptions,
    IRepository<Tenant> tenants,
    IRepository<Notification> notifications,
    IRepository<NotificationRecipient> notificationRecipients,
    INotificationDispatcher dispatcher,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IExecutionContextOverride executionContext,
    IClock clock,
    IPasswordHasherService passwordHasher,
    IWhatsAppSenderResolver whatsAppResolver,
    IOptions<AppOptions> appOptions,
    ILogger<StudentRegistrationService> logger,
    IValidator<CreateRegistrationLinkRequest> createLinkValidator,
    IValidator<StudentSignupRequest> signupValidator) : IStudentRegistrationService
{
    private const int TokenBytes = 24;

    // --- Teacher-facing ---

    public async Task<RegistrationLinkDto> CreateLinkAsync(
        CreateRegistrationLinkRequest request, CancellationToken ct = default)
    {
        await createLinkValidator.ValidateAndThrowAsync(request, ct);
        var tenantId = RequireTenant();

        string? groupName = null;
        if (request.GroupId is { } groupId)
        {
            var group = await groups.GetByIdAsync(groupId, ct)
                ?? throw new NotFoundException(nameof(Group), groupId);
            groupName = group.Name;
        }

        string? planName = null;
        if (request.PaymentPlanId is { } planId)
        {
            var plan = await plans.GetByIdAsync(planId, ct)
                ?? throw new NotFoundException(nameof(PaymentPlan), planId);
            // Online-only students never attend, so a per-session plan would never bill
            // them — and with nothing to pay their lessons would stay locked forever.
            if (request.IsOnlineOnly && plan.BillingCycle == BillingCycle.PerSession)
                throw new ConflictException(ValidationMessages.L(
                    "Online-only students cannot use a per-session plan — they never attend sessions. Pick a monthly, quarterly or one-time plan.",
                    "لا يمكن للطلاب الأونلاين استخدام خطة بالحصة — فهم لا يحضرون حصصًا. اختر خطة شهرية أو ربع سنوية أو لمرة واحدة."));
            planName = plan.Name;
        }

        var link = new StudentRegistrationLink
        {
            TenantId = tenantId,
            Token = TokenGenerator.CreateUrlSafeToken(TokenBytes),
            Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            GradeLevel = GradeLevels.Normalize(request.GradeLevel),
            GroupId = request.GroupId,
            ExpiresAtUtc = request.ExpiresAtUtc,
            MaxUses = request.MaxUses,
            AutoApprove = request.AutoApprove,
            IsOnlineOnly = request.IsOnlineOnly,
            PaymentPlanId = request.PaymentPlanId
        };
        await links.AddAsync(link, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(link, groupName, planName, pendingCount: 0);
    }

    public async Task<IReadOnlyList<RegistrationLinkDto>> GetLinksAsync(CancellationToken ct = default)
    {
        var rows = await links.Query().OrderByDescending(l => l.CreatedAtUtc).ToListAsync(ct);

        var groupNames = await GroupNamesAsync(rows.Select(l => l.GroupId), ct);
        var planNames = await PlanNamesAsync(rows.Select(l => l.PaymentPlanId), ct);
        var pendingCounts = await students.Query()
            .Where(s => s.RegistrationStatus == StudentRegistrationStatus.Pending && s.RegistrationLinkId != null)
            .GroupBy(s => s.RegistrationLinkId!.Value)
            .Select(g => new { LinkId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.LinkId, g => g.Count, ct);

        return rows.Select(l => ToDto(
                l,
                l.GroupId is { } gid ? groupNames.GetValueOrDefault(gid) : null,
                l.PaymentPlanId is { } pid ? planNames.GetValueOrDefault(pid) : null,
                pendingCounts.GetValueOrDefault(l.Id)))
            .ToList();
    }

    public async Task<RegistrationLinkDto> RevokeLinkAsync(Guid linkId, CancellationToken ct = default)
    {
        var link = await links.GetByIdAsync(linkId, ct)
            ?? throw new NotFoundException(nameof(StudentRegistrationLink), linkId);
        link.IsRevoked = true;
        await unitOfWork.SaveChangesAsync(ct);

        var groupName = link.GroupId is { } gid
            ? await groups.Query().Where(g => g.Id == gid).Select(g => g.Name).FirstOrDefaultAsync(ct)
            : null;
        var planName = link.PaymentPlanId is { } pid
            ? await plans.Query().Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct)
            : null;
        var pendingCount = await students.Query()
            .CountAsync(s => s.RegistrationLinkId == link.Id
                && s.RegistrationStatus == StudentRegistrationStatus.Pending, ct);
        return ToDto(link, groupName, planName, pendingCount);
    }

    public async Task<IReadOnlyList<PendingSignupDto>> GetPendingAsync(CancellationToken ct = default)
    {
        var pending = await students.Query()
            .Where(s => s.RegistrationStatus == StudentRegistrationStatus.Pending)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync(ct);
        if (pending.Count == 0) return [];

        var userIds = pending.Where(s => s.UserId is not null).Select(s => s.UserId!.Value).ToList();
        var emails = await users.Query().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        var linkIds = pending.Where(s => s.RegistrationLinkId is not null)
            .Select(s => s.RegistrationLinkId!.Value).Distinct().ToList();
        var linkRows = await links.Query().Where(l => linkIds.Contains(l.Id)).ToListAsync(ct);
        var groupNames = await GroupNamesAsync(linkRows.Select(l => l.GroupId), ct);
        var planNames = await PlanNamesAsync(linkRows.Select(l => l.PaymentPlanId), ct);
        var linksById = linkRows.ToDictionary(l => l.Id);

        return pending.Select(s =>
        {
            var link = s.RegistrationLinkId is { } lid ? linksById.GetValueOrDefault(lid) : null;
            return new PendingSignupDto(
                s.Id, s.FullName, s.FullNameAr, s.GradeLevel, s.PhoneNumber,
                s.UserId is { } uid ? emails.GetValueOrDefault(uid) : null,
                link?.Name,
                link?.GroupId is { } gid ? groupNames.GetValueOrDefault(gid) : null,
                s.CreatedAtUtc,
                s.IsOnlineOnly,
                link?.PaymentPlanId is { } pid ? planNames.GetValueOrDefault(pid) : null);
        }).ToList();
    }

    public async Task<ApproveSignupResultDto> ApproveAsync(Guid studentId, CancellationToken ct = default)
    {
        var tenantId = RequireTenant();
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        if (student.RegistrationStatus != StudentRegistrationStatus.Pending)
            throw new ConflictException(ValidationMessages.L(
                "This signup is not awaiting approval.", "طلب التسجيل هذا ليس في انتظار الموافقة."));

        student.RegistrationStatus = StudentRegistrationStatus.Approved;
        var user = student.UserId is { } userId ? await users.GetByIdAsync(userId, ct) : null;
        if (user is not null) user.IsActive = true;
        var parentAccount = await FindLockedParentAccountAsync(student, ct);
        var parentPassword = parentAccount is { } locked ? UnlockParentAccount(locked.User) : null;

        var link = student.RegistrationLinkId is { } linkId ? await links.GetByIdAsync(linkId, ct) : null;
        var enrolled = await TryEnrollInPresetGroupAsync(student, link, ct);
        var subscribed = await TrySubscribeToPresetPlanAsync(student, link, ct);

        // Two teachers approving at once read the same code counter; the loser's save hits
        // the concurrency token (or the counter's primary key on a center's very first code),
        // re-reads the counter and takes the next number.
        var sequence = await AssignExternalCodeAsync(student, null, ct);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException) when (sequence is not null && attempt < 5)
            {
                await unitOfWork.ReloadAsync(sequence, ct);
                await AssignExternalCodeAsync(student, sequence, ct);
            }
        }

        // Best-effort: hand out the logins. Never rolls back the approval — the teacher sees
        // the parent's temporary password in the response when its WhatsApp did not land.
        var tenant = await tenants.GetByIdAsync(tenantId, ct);
        var parentSent = false;
        if (tenant is not null)
        {
            if (parentAccount is { } unlocked)
                parentSent = await SendParentCredentialsWhatsAppAsync(
                    tenant, unlocked.Parent, unlocked.User.Email!, parentPassword!);
            await SendApprovedWhatsAppAsync(tenant, student, user?.Email, ct);
        }

        return new ApproveSignupResultDto(StudentService.ToDto(student), enrolled, subscribed,
            parentAccount?.User.Email, parentPassword, parentSent);
    }

    public async Task RejectAsync(Guid studentId, CancellationToken ct = default)
    {
        RequireTenant();
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        if (student.RegistrationStatus != StudentRegistrationStatus.Pending)
            throw new ConflictException(ValidationMessages.L(
                "This signup is not awaiting approval.", "طلب التسجيل هذا ليس في انتظار الموافقة."));

        // The status survives on the soft-deleted row for audit; the login is soft-deleted
        // too so the auto-generated email frees no confusing "inactive account" behind.
        student.RegistrationStatus = StudentRegistrationStatus.Rejected;
        students.Remove(student); // converted to soft delete by the persistence layer
        if (student.UserId is { } userId && await users.GetByIdAsync(userId, ct) is { } user)
        {
            user.IsActive = false;
            users.Remove(user); // soft delete
        }

        // The parent (and its login) the signup created goes too, unless the teacher has since
        // linked that parent to another student. The link rows stay, like the student row.
        var parentIds = await parentLinks.Query()
            .Where(l => l.StudentId == student.Id).Select(l => l.ParentId).ToListAsync(ct);
        foreach (var parentId in parentIds)
        {
            var linkedElsewhere = await parentLinks.Query()
                .AnyAsync(l => l.ParentId == parentId && l.StudentId != student.Id, ct);
            if (linkedElsewhere || await parents.GetByIdAsync(parentId, ct) is not { } parent) continue;
            parents.Remove(parent); // soft delete
            if (parent.UserId is { } parentUserId && await users.GetByIdAsync(parentUserId, ct) is { } parentUser)
            {
                parentUser.IsActive = false;
                users.Remove(parentUser); // soft delete
            }
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    // --- Public (anonymous) ---

    public async Task<RegistrationLinkInfoDto> GetLinkInfoAsync(string token, CancellationToken ct = default)
    {
        var (link, tenant) = await ResolveValidLinkAsync(token, ct);
        executionContext.Set(link.TenantId, null, []);

        var groupName = link.GroupId is { } groupId
            ? await groups.Query().Where(g => g.Id == groupId).Select(g => g.Name).FirstOrDefaultAsync(ct)
            : null;
        return new RegistrationLinkInfoDto(tenant.Name, tenant.NameAr, link.GradeLevel, groupName,
            link.IsOnlineOnly, appOptions.Value.DefaultPhoneCountryCode);
    }

    public async Task<SignupResultDto> SignUpAsync(
        string token, StudentSignupRequest request, CancellationToken ct = default)
    {
        await signupValidator.ValidateAndThrowAsync(request, ct);
        var (link, tenant) = await ResolveValidLinkAsync(token, ct);
        executionContext.Set(link.TenantId, null, []);

        await GuardCapacityAsync(tenant, ct);
        await GuardDuplicateSignupAsync(request.PhoneNumber, ct);

        var student = new Student
        {
            TenantId = tenant.Id,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            FirstNameAr = request.FirstNameAr.Trim(),
            LastNameAr = request.LastNameAr.Trim(),
            // A preset on the link wins: the form hides the field in that case.
            GradeLevel = link.GradeLevel ?? GradeLevels.Normalize(request.GradeLevel),
            PhoneNumber = request.PhoneNumber.Trim(),
            EnrollmentDateUtc = clock.UtcNow,
            // The link decides the mode: an online-only link mints online-only students.
            IsOnlineOnly = link.IsOnlineOnly,
            RegistrationStatus = link.AutoApprove
                ? StudentRegistrationStatus.Approved
                : StudentRegistrationStatus.Pending,
            RegistrationLinkId = link.Id
        };
        await students.AddAsync(student, ct);

        // Same login provisioning as a teacher-created student, except the student picked
        // the password themselves — so no MustChangePassword. Unless the link auto-approves,
        // the account stays locked (IsActive = false) until the teacher approves the signup.
        var localBase = StudentService.BuildEmailLocalPart(request.FirstName, request.LastName);
        var domain = $"{tenant.Slug}.app";
        var email = await StudentService.GenerateUniqueEmailAsync(users, localBase, domain, ct);
        var user = new User
        {
            TenantId = tenant.Id,
            FirstName = student.FirstName,
            LastName = student.LastName,
            FirstNameAr = student.FirstNameAr,
            LastNameAr = student.LastNameAr,
            Email = email,
            PhoneNumber = student.PhoneNumber,
            PasswordHash = passwordHasher.Hash(request.Password),
            IsActive = link.AutoApprove
        };
        await users.AddAsync(user, ct);
        var studentRole = await roles.Query().FirstAsync(r => r.Name == RoleNames.Student, ct);
        await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = studentRole.Id }, ct);
        student.UserId = user.Id;

        var (parent, parentUser) = await AttachParentAsync(student, tenant, request, email, ct);
        string? parentPassword = null;
        StudentCodeSequence? sequence = null;
        if (link.AutoApprove)
        {
            parentPassword = UnlockParentAccount(parentUser);
            await TryEnrollInPresetGroupAsync(student, link, ct);
            await TrySubscribeToPresetPlanAsync(student, link, ct);
            sequence = await AssignExternalCodeAsync(student, null, ct);
        }
        link.UsesCount++;

        // Two check-then-act races end here. The global email unique index (same as the
        // teacher-facing create flow): regenerate the running number — the parent login
        // follows the student's, so it needs no counter of its own. And, on an auto-approve
        // link, the code counter: re-read it and take the next number.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException) when (attempt < 5)
            {
                email = user.Email = await StudentService.GenerateUniqueEmailAsync(users, localBase, domain, ct);
                parent.Email = parentUser.Email = ParentLoginEmail(email);
                if (sequence is not null)
                {
                    await unitOfWork.ReloadAsync(sequence, ct);
                    await AssignExternalCodeAsync(student, sequence, ct);
                }
            }
        }

        await NotifyStaffOfSignupAsync(tenant, student, link.AutoApprove, ct);
        var parentCredentialsSent = parentPassword is not null
            && await SendParentCredentialsWhatsAppAsync(tenant, parent, parentUser.Email!, parentPassword);
        if (link.AutoApprove)
            await SendApprovedWhatsAppAsync(tenant, student, email, ct);
        logger.LogInformation("Student signup {StudentId} via link {LinkId} for tenant {TenantId} (auto-approve: {Auto})",
            student.Id, link.Id, tenant.Id, link.AutoApprove);
        return new SignupResultDto(email, tenant.Name, tenant.NameAr, link.AutoApprove, parentCredentialsSent);
    }

    // --- Helpers ---

    private async Task<(StudentRegistrationLink Link, Tenant Tenant)> ResolveValidLinkAsync(
        string token, CancellationToken ct)
    {
        var trimmed = token.Trim();
        // No principal on the public endpoints, so the tenant filter would hide every link;
        // this single cross-tenant lookup is what establishes the scope for everything after.
        var link = await links.Query().IgnoreQueryFilters()
            .FirstOrDefaultAsync(l => l.Token == trimmed, ct);
        if (link is null || link.IsRevoked
            || (link.ExpiresAtUtc is { } expiry && clock.UtcNow >= expiry))
            throw new NotFoundException(nameof(StudentRegistrationLink), trimmed);

        var tenant = await tenants.GetByIdAsync(link.TenantId, ct);
        if (tenant is null || !tenant.IsActive || tenant.ApprovalStatus != TenantApprovalStatus.Approved)
            throw new NotFoundException(nameof(StudentRegistrationLink), trimmed);

        if (link.MaxUses is { } max && link.UsesCount >= max)
            throw new ConflictException(ValidationMessages.L(
                "This registration link has reached its signup limit.",
                "وصل رابط التسجيل هذا إلى الحد الأقصى للتسجيلات."));

        return (link, tenant);
    }

    private async Task GuardCapacityAsync(Tenant tenant, CancellationToken ct)
    {
        // Pending signups count too — otherwise a burst of signups could overshoot the cap
        // before the teacher approves any of them.
        var count = await students.Query().CountAsync(ct);
        if (count >= tenant.MaxStudents)
            throw new ConflictException(ValidationMessages.L(
                "The center cannot accept new signups right now. Please contact your teacher.",
                "لا يمكن للسنتر قبول تسجيلات جديدة حاليًا. يرجى التواصل مع معلمك."));
    }

    private async Task GuardDuplicateSignupAsync(string phoneNumber, CancellationToken ct)
    {
        // The validator's normalizer, not WhatsAppLink's: it accepted this number, so it is the
        // one that maps "0101…", "+20 0101…" and "101…" to the same digits.
        var countryCode = appOptions.Value.DefaultPhoneCountryCode;
        var digits = RegistrationPhoneNumber.TryNormalize(phoneNumber, countryCode);
        if (digits is null) return;

        // Link-originated students only — teacher-created rows may carry a shared family
        // phone and must not block a sibling's signup. Approved rows count too, otherwise
        // an auto-approve link would mint a duplicate account on every double-submit.
        // Small set (capped by Tenant.MaxStudents), so normalizing in memory is fine and
        // catches "0101…" vs "+20101…" vs Arabic-Indic digits as the same phone.
        var signups = await students.Query()
            .Where(s => s.RegistrationLinkId != null)
            .Select(s => new { s.PhoneNumber, s.RegistrationStatus })
            .ToListAsync(ct);
        var match = signups.FirstOrDefault(s => RegistrationPhoneNumber.TryNormalize(s.PhoneNumber, countryCode) == digits);
        if (match is null) return;

        throw new ConflictException(match.RegistrationStatus == StudentRegistrationStatus.Pending
            ? ValidationMessages.L(
                "A signup with this phone number is already awaiting approval.",
                "يوجد طلب تسجيل بهذا الرقم في انتظار الموافقة بالفعل.")
            : ValidationMessages.L(
                "This phone number is already registered. Please contact your teacher.",
                "هذا الرقم مسجّل بالفعل. يرجى التواصل مع معلمك."));
    }

    /// <summary>Creates the parent the form named, linked to this student only, with a login
    /// that stays locked (IsActive = false, unknown random password) until the signup is
    /// approved — an anonymous form must not mint a live account by itself.</summary>
    private async Task<(Parent Parent, User User)> AttachParentAsync(
        Student student, Tenant tenant, StudentSignupRequest request, string studentEmail, CancellationToken ct)
    {
        var name = request.ParentName!.Trim();

        // One free-text name field on the form; split on the first space, falling back to
        // the whole name for the last name so single-word entries still satisfy the model.
        var parts = name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parent = new Parent
        {
            TenantId = tenant.Id,
            FirstName = parts[0],
            LastName = parts.Length > 1 ? parts[1] : parts[0],
            PhoneNumber = string.IsNullOrWhiteSpace(request.ParentPhoneNumber)
                ? null
                : request.ParentPhoneNumber.Trim(),
            Email = ParentLoginEmail(studentEmail)
        };
        // An anonymous signup must never attach an existing parent's account based only
        // on a supplied phone/email. A fresh login grants access to this student alone.
        var user = new User
        {
            TenantId = tenant.Id,
            FirstName = parent.FirstName,
            LastName = parent.LastName,
            Email = parent.Email,
            PhoneNumber = parent.PhoneNumber,
            PasswordHash = passwordHasher.Hash(StudentService.GenerateTempPassword()),
            IsActive = false,
            MustChangePassword = true
        };
        await users.AddAsync(user, ct);
        var parentRole = await roles.Query().FirstAsync(r => r.Name == RoleNames.Parent, ct);
        await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = parentRole.Id }, ct);
        parent.UserId = user.Id;
        await parents.AddAsync(parent, ct);
        await parentLinks.AddAsync(new StudentParent
        {
            TenantId = tenant.Id,
            StudentId = student.Id,
            ParentId = parent.Id,
            RelationshipType = request.ParentRelationship,
            IsPrimaryContact = true
        }, ct);
        return (parent, user);
    }

    /// <summary>"alihassan3@center.app" → "alihassan3.parent@center.app". The student's
    /// running number is already unique (and never contains a dot), so the parent login is
    /// too — no second counter for concurrent signups to race on.</summary>
    private static string ParentLoginEmail(string studentEmail)
    {
        var at = studentEmail.IndexOf('@');
        return $"{studentEmail[..at]}.parent{studentEmail[at..]}";
    }

    /// <summary>The signup's parent login, while it is still locked. A parent the teacher
    /// linked by hand, or one whose login is already live, is left alone: approving a
    /// child must never reset a working account's password.</summary>
    private async Task<(Parent Parent, User User)?> FindLockedParentAccountAsync(Student student, CancellationToken ct)
    {
        var parentIds = await parentLinks.Query()
            .Where(l => l.StudentId == student.Id && l.IsPrimaryContact)
            .Select(l => l.ParentId)
            .ToListAsync(ct);
        foreach (var parent in await parents.Query().Where(p => parentIds.Contains(p.Id) && p.UserId != null).ToListAsync(ct))
            if (await users.GetByIdAsync(parent.UserId!.Value, ct) is { IsActive: false } user)
                return (parent, user);
        return null;
    }

    /// <summary>Activates the parent login with a fresh temporary password and returns it —
    /// the only moment it exists in the clear.</summary>
    private string UnlockParentAccount(User parentUser)
    {
        var password = StudentService.GenerateTempPassword();
        parentUser.PasswordHash = passwordHasher.Hash(password);
        parentUser.MustChangePassword = true;
        parentUser.IsActive = true;
        return password;
    }

    /// <summary>Gives an approved student the center's next numeric code, unless the teacher
    /// already typed one. Pass the counter back in (after reloading it) to retry a conflicted
    /// save. Returns the counter row, or null when no code was assigned.</summary>
    private async Task<StudentCodeSequence?> AssignExternalCodeAsync(
        Student student, StudentCodeSequence? sequence, CancellationToken ct)
    {
        if (sequence is null)
        {
            if (!string.IsNullOrWhiteSpace(student.ExternalCode)) return null;
            sequence = await codeSequences.GetByIdAsync(student.TenantId, ct);
            if (sequence is null)
            {
                sequence = new StudentCodeSequence { Id = student.TenantId, TenantId = student.TenantId };
                await codeSequences.AddAsync(sequence, ct);
            }
        }

        // Read the committed value rather than the tracked one: after a failed first insert
        // the tracked row still holds this attempt's number, and reusing it would skip one.
        var committed = await codeSequences.Query()
            .Where(s => s.Id == sequence.Id)
            .Select(s => (int?)s.LastValue)
            .FirstOrDefaultAsync(ct) ?? 0;
        sequence.LastValue = Math.Max(committed, await HighestNumericCodeAsync(ct)) + 1;
        student.ExternalCode = sequence.LastValue.ToString(CultureInfo.InvariantCulture);
        return sequence;
    }

    /// <summary>The highest running-number code already in the center — typed by the teacher
    /// or imported — so an assigned code continues their numbering and never duplicates one.
    /// Codes longer than 9 digits are IDs (national ID, card numbers), not running numbers.
    /// One small query: the set is capped by Tenant.MaxStudents.</summary>
    private async Task<int> HighestNumericCodeAsync(CancellationToken ct)
    {
        var codes = await students.Query()
            .Where(s => s.ExternalCode != null)
            .Select(s => s.ExternalCode!)
            .ToListAsync(ct);
        var highest = 0;
        foreach (var code in codes)
        {
            var folded = new string(code.Trim().Select(WhatsAppLink.FoldDigit).ToArray());
            if (folded.Length <= 9
                && int.TryParse(folded, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                && n > highest)
                highest = n;
        }
        return highest;
    }

    /// <summary>Sends after the commit, so it ignores the request's token: a client that hangs
    /// up must not cancel the only delivery of a password that is never stored.</summary>
    private async Task<bool> SendParentCredentialsWhatsAppAsync(
        Tenant tenant, Parent parent, string email, string password)
    {
        try
        {
            var digits = RegistrationPhoneNumber.TryNormalize(parent.PhoneNumber, appOptions.Value.DefaultPhoneCountryCode);
            if (digits is null) return false;
            var route = whatsAppResolver.Resolve(tenant.WhatsAppGateway,
                tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, tenant.NexusWaInstanceId);
            if (!route.CanSend) return false;
            var text =
                $"🏫 {MessageBranding.Signature(MessageBranding.CenterName(tenant.Name, tenant.NameAr))}\n" +
                "حساب ولي الأمر / Parent account\n\n" +
                $"Login / رابط الدخول: {appOptions.Value.PublicWebUrl.TrimEnd('/')}/login\n" +
                $"Email / اسم المستخدم: {email}\n" +
                $"Password / كلمة المرور: {password}\n\n" +
                "Change your temporary password after signing in. / غيّر كلمة المرور المؤقتة بعد تسجيل الدخول.";
            return await route.SendAsync(digits, text, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send parent credentials for {ParentId}", parent.Id);
            return false;
        }
    }

    private async Task<bool> TryEnrollInPresetGroupAsync(
        Student student, StudentRegistrationLink? link, CancellationToken ct)
    {
        if (link?.GroupId is not { } groupId) return false;
        var group = await groups.Query().FirstOrDefaultAsync(g => g.Id == groupId && g.IsActive, ct);
        if (group is null) return false;

        var existing = await groupStudents.Query()
            .FirstOrDefaultAsync(gs => gs.GroupId == groupId && gs.StudentId == student.Id, ct);
        if (existing is not null)
        {
            if (existing.Status != GroupStudentStatus.Active)
            {
                existing.Status = GroupStudentStatus.Active;
                existing.EnrolledAtUtc = clock.UtcNow;
            }
            return true;
        }

        if (group.Capacity is { } capacity)
        {
            var active = await groupStudents.Query()
                .CountAsync(gs => gs.GroupId == groupId && gs.Status == GroupStudentStatus.Active, ct);
            if (active >= capacity) return false;
        }

        await groupStudents.AddAsync(new GroupStudent
        {
            GroupId = groupId,
            StudentId = student.Id,
            EnrolledAtUtc = clock.UtcNow
        }, ct);
        return true;
    }

    /// <summary>Mirrors <see cref="TryEnrollInPresetGroupAsync"/> for the preset payment plan:
    /// same semantics as the teacher assigning the plan from the student page (start = now,
    /// no group scope), skipped when the plan is gone, idempotent when already subscribed.
    /// For an online-only student this is what puts a payable balance on the portal.</summary>
    private async Task<bool> TrySubscribeToPresetPlanAsync(
        Student student, StudentRegistrationLink? link, CancellationToken ct)
    {
        if (link?.PaymentPlanId is not { } planId) return false;
        if (await plans.GetByIdAsync(planId, ct) is null) return false; // soft-deleted since

        var alreadyActive = await subscriptions.Query().AnyAsync(s =>
            s.StudentId == student.Id && s.PaymentPlanId == planId && s.Status == SubscriptionStatus.Active, ct);
        if (alreadyActive) return true;

        await subscriptions.AddAsync(new StudentSubscription
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            PaymentPlanId = planId,
            StartDateUtc = clock.UtcNow
        }, ct);
        return true;
    }

    private async Task<Dictionary<Guid, string>> GroupNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0
            ? new Dictionary<Guid, string>()
            : await groups.Query().Where(g => wanted.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
    }

    private async Task<Dictionary<Guid, string>> PlanNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0
            ? new Dictionary<Guid, string>()
            : await plans.Query().Where(p => wanted.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
    }

    private async Task NotifyStaffOfSignupAsync(
        Tenant tenant, Student student, bool autoApproved, CancellationToken ct)
    {
        // Best-effort: a notification hiccup must never fail a signup that already committed.
        try
        {
            var staffRoleIds = await roles.Query()
                .Where(r => r.Name == RoleNames.Teacher || r.Name == RoleNames.CenterAdmin)
                .Select(r => r.Id)
                .ToListAsync(ct);
            var staffUserIds = await userRoles.Query()
                .Where(ur => staffRoleIds.Contains(ur.RoleId))
                .Join(users.Query().Where(u => u.TenantId == tenant.Id && u.IsActive),
                    ur => ur.UserId, u => u.Id, (_, u) => u.Id)
                .Distinct()
                .ToListAsync(ct);
            if (staffUserIds.Count == 0) return;

            var notification = new Notification
            {
                TenantId = tenant.Id,
                Type = NotificationType.StudentSignup,
                Title = "New student signup / تسجيل طالب جديد",
                Message = autoApproved
                    ? $"{student.FullName} ({student.GradeLevel ?? "—"}) joined through a registration link." +
                      $" / انضم الطالب {student.FullNameAr} عبر رابط التسجيل."
                    : $"{student.FullName} ({student.GradeLevel ?? "—"}) signed up and is awaiting approval." +
                      $" / سجّل الطالب {student.FullNameAr} وهو في انتظار الموافقة.",
                CreatedAtUtc = clock.UtcNow,
                RelatedEntityType = nameof(Student),
                RelatedEntityId = student.Id
            };
            await notifications.AddAsync(notification, ct);
            foreach (var userId in staffUserIds)
                await notificationRecipients.AddAsync(
                    new NotificationRecipient { NotificationId = notification.Id, UserId = userId }, ct);
            await unitOfWork.SaveChangesAsync(ct);
            await dispatcher.DispatchAsync(notification, staffUserIds, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify staff about signup {StudentId}", student.Id);
        }
    }

    private async Task SendApprovedWhatsAppAsync(
        Tenant tenant, Student student, string? email, CancellationToken ct)
    {
        var digits = RegistrationPhoneNumber.TryNormalize(student.PhoneNumber, appOptions.Value.DefaultPhoneCountryCode);
        if (digits is null || email is null) return;

        var url = appOptions.Value.PublicWebUrl.TrimEnd('/');
        var text =
            $"🏫 {MessageBranding.Signature(MessageBranding.CenterName(tenant.Name, tenant.NameAr))}\n" +
            $"{student.FullName}\n\n" +
            "Your signup was approved — you can sign in now / تمت الموافقة على تسجيلك — يمكنك الدخول الآن\n\n" +
            $"Login / تسجيل الدخول: {url}/login\n" +
            $"Email / البريد الإلكتروني: {email}\n" +
            "Password / كلمة المرور: the one you chose at signup / التي اخترتها عند التسجيل";
        try
        {
            var route = whatsAppResolver.Resolve(tenant.WhatsAppGateway,
                tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, tenant.NexusWaInstanceId);
            await route.SendAsync(digits, text, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send approval WhatsApp for {StudentId}", student.Id);
        }
    }

    private RegistrationLinkDto ToDto(
        StudentRegistrationLink link, string? groupName, string? planName, int pendingCount) => new(
        link.Id, link.Name, link.GradeLevel, link.GroupId, groupName, link.PaymentPlanId, planName,
        $"{appOptions.Value.PublicWebUrl.TrimEnd('/')}/join/{link.Token}",
        link.ExpiresAtUtc, link.MaxUses, link.UsesCount, pendingCount,
        link.AutoApprove,
        link.IsOnlineOnly,
        link.IsRevoked,
        link.ExpiresAtUtc is { } expiry && clock.UtcNow >= expiry,
        link.CreatedAtUtc);

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
}
