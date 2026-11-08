using System.Security.Cryptography;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Students;

public interface IStudentService
{
    Task<PagedResult<StudentListItemDto>> GetPagedAsync(int page, int pageSize, string? search, bool? isActive, CancellationToken ct = default);
    Task<StudentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<StudentCreatedDto> CreateAsync(CreateStudentRequest request, CancellationToken ct = default);

    /// <summary>
    /// As <see cref="CreateAsync(CreateStudentRequest, CancellationToken)"/>, but lets a caller
    /// suppress the credential WhatsApp and pin the initial password. Roster import passes
    /// sendCredentials: false — the send is awaited inline, so a 150-row import would otherwise
    /// make 150 blocking gateway calls inside one request, and any phone number the sheet mangled
    /// would receive a working login — and passes the student's phone number as the password, so
    /// the credentials stay knowable without any message having gone out. The teacher sends them
    /// afterwards from the student page, one student at a time.
    /// </summary>
    Task<StudentCreatedDto> CreateAsync(
        CreateStudentRequest request, bool sendCredentials, string? passwordOverride = null, CancellationToken ct = default);
    Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Resets the student's portal password to their phone number (digits only) and sends the
    /// email + password to that phone over WhatsApp. Hashes are one-way, so a "resend" must set
    /// a known password first; the phone number keeps it predictable for the teacher, and
    /// MustChangePassword stays on so the student picks their own at first login.
    /// </summary>
    Task<StudentCredentialsDto> SendCredentialsAsync(Guid id, CancellationToken ct = default);
}

public sealed class StudentService(
    IRepository<Student> students,
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IRepository<Parent> parents,
    IRepository<StudentParent> parentLinks,
    IRepository<Tenant> tenants,
    IRepository<RefreshToken> refreshTokens,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IPasswordHasherService passwordHasher,
    IWhatsAppSenderResolver whatsAppResolver,
    IOptions<AppOptions> appOptions,
    ILogger<StudentService> logger,
    IValidator<CreateStudentRequest> createValidator,
    IValidator<UpdateStudentRequest> updateValidator) : IStudentService
{
    public async Task<PagedResult<StudentListItemDto>> GetPagedAsync(
        int page, int pageSize, string? search, bool? isActive, CancellationToken ct = default)
    {
        // Pending registration-link signups live on the approvals page, not the roster.
        var query = students.Query()
            .Where(s => s.RegistrationStatus != StudentRegistrationStatus.Pending);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(s =>
                s.FirstName.Contains(term) ||
                s.LastName.Contains(term) ||
                (s.FirstNameAr != null && s.FirstNameAr.Contains(term)) ||
                (s.LastNameAr != null && s.LastNameAr.Contains(term)) ||
                (s.PhoneNumber != null && s.PhoneNumber.Contains(term)) ||
                (s.ExternalCode != null && s.ExternalCode.Contains(term)));
        }

        if (isActive is not null)
            query = query.Where(s => s.IsActive == isActive);

        return await query
            .OrderBy(s => s.FirstName).ThenBy(s => s.LastName)
            .Select(s => new StudentListItemDto(s.Id, s.FirstName + " " + s.LastName, s.FirstNameAr + " " + s.LastNameAr, s.GradeLevel, s.PhoneNumber, s.IsActive, s.IsOnlineOnly))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<StudentDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);
        return ToDto(student);
    }

    public Task<StudentCreatedDto> CreateAsync(CreateStudentRequest request, CancellationToken ct = default) =>
        CreateAsync(request, sendCredentials: true, passwordOverride: null, ct);

    public async Task<StudentCreatedDto> CreateAsync(
        CreateStudentRequest request, bool sendCredentials, string? passwordOverride = null, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var tenantId = RequireTenant();
        var tenant = await tenants.GetByIdAsync(tenantId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        var student = new Student
        {
            TenantId = tenantId,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            FirstNameAr = request.FirstNameAr.Trim(),
            LastNameAr = request.LastNameAr.Trim(),
            GradeLevel = request.GradeLevel,
            PhoneNumber = request.PhoneNumber,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender,
            Notes = request.Notes,
            ExternalCode = request.ExternalCode,
            EnrollmentDateUtc = clock.UtcNow,
            IsOnlineOnly = request.IsOnlineOnly
        };
        await students.AddAsync(student, ct);

        // Auto-provision a portal login: an email derived from the English name + a running
        // number under the center's own slug, and a one-time password (random unless the caller
        // pinned one) the student must change on first login. The plaintext password lives only
        // in this local until it is hashed and (best-effort) messaged.
        var localBase = BuildEmailLocalPart(request.FirstName, request.LastName);
        var domain = $"{tenant.Slug}.app";
        var email = await GenerateUniqueEmailAsync(users, localBase, domain, ct);
        var tempPassword = passwordOverride ?? GenerateTempPassword();

        var user = new User
        {
            TenantId = tenantId,
            FirstName = student.FirstName,
            LastName = student.LastName,
            FirstNameAr = student.FirstNameAr,
            LastNameAr = student.LastNameAr,
            Email = email,
            PhoneNumber = student.PhoneNumber,
            PasswordHash = passwordHasher.Hash(tempPassword),
            MustChangePassword = true
        };
        await users.AddAsync(user, ct);
        var studentRole = await roles.Query().FirstAsync(r => r.Name == RoleNames.Student, ct);
        await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = studentRole.Id }, ct);
        student.UserId = user.Id;

        await AttachParentsAsync(student, tenantId, request.Parents, ct);

        // The email pre-check is check-then-act against a GLOBAL unique index, so two
        // concurrent creations that normalise to the same local-part can both pick the same
        // running number and race the insert. On a duplicate-key failure, regenerate the
        // number (the winner is now committed and visible) and retry, so a collision yields
        // "name2@…" instead of a 500 that discards the whole enrolment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException) when (attempt < 5)
            {
                email = user.Email = await GenerateUniqueEmailAsync(users, localBase, domain, ct);
            }
        }

        // After the row is committed, deliver the credentials. Best-effort: a messaging outage
        // never rolls back the enrolment — the operator still sees the credentials in the response.
        var sentWhatsApp = sendCredentials
            && await SendCredentialsWhatsAppAsync(tenant, student, email, tempPassword, ct);
        return new StudentCreatedDto(ToDto(student), email, tempPassword, sentWhatsApp);
    }

    public async Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);

        student.FirstName = request.FirstName.Trim();
        student.LastName = request.LastName.Trim();
        student.FirstNameAr = request.FirstNameAr.Trim();
        student.LastNameAr = request.LastNameAr.Trim();
        student.GradeLevel = request.GradeLevel;
        student.PhoneNumber = request.PhoneNumber;
        student.DateOfBirth = request.DateOfBirth;
        student.Gender = request.Gender;
        student.Notes = request.Notes;
        student.ExternalCode = request.ExternalCode;
        student.IsActive = request.IsActive;
        student.IsOnlineOnly = request.IsOnlineOnly;

        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(student);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);

        students.Remove(student); // converted to soft delete by the persistence layer
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<StudentCredentialsDto> SendCredentialsAsync(Guid id, CancellationToken ct = default)
    {
        var tenantId = RequireTenant();
        var tenant = await tenants.GetByIdAsync(tenantId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);

        var user = student.UserId is { } userId ? await users.GetByIdAsync(userId, ct) : null;
        if (user?.Email is not { } email)
            throw new ConflictException(ValidationMessages.L(
                "This student has no portal login yet.", "لا يوجد حساب بوابة لهذا الطالب بعد."));

        var password = PasswordFromPhone(student.PhoneNumber)
            ?? throw new ConflictException(ValidationMessages.L(
                "Add a valid phone number to this student first — it becomes the password and the WhatsApp destination.",
                "أضف رقم هاتف صحيحًا للطالب أولًا — فهو كلمة المرور ووجهة رسالة واتساب."));

        user.PasswordHash = passwordHasher.Hash(password);
        user.MustChangePassword = true;

        // A reset that leaves old sessions alive hasn't reset anything: mirror
        // AuthService.ChangePasswordAsync and sign every existing device out.
        var activeTokens = await refreshTokens.Query()
            .Where(t => t.UserId == user.Id && t.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
            token.RevokedAtUtc = clock.UtcNow;

        await unitOfWork.SaveChangesAsync(ct);

        // Reset first, send second: if the gateway is down the teacher still sees the (now
        // valid) credentials in the response and can share them manually.
        var sent = await SendCredentialsWhatsAppAsync(tenant, student, email, password, ct);
        return new StudentCredentialsDto(email, password, sent);
    }

    private async Task AttachParentsAsync(
        Student student, Guid tenantId, IReadOnlyList<CreateStudentParentLink>? links, CancellationToken ct)
    {
        if (links is not { Count: > 0 }) return;

        var linked = new HashSet<Guid>();
        foreach (var link in links)
        {
            Guid parentId;
            if (link.ParentId is { } existingId)
            {
                var parent = await parents.GetByIdAsync(existingId, ct)
                    ?? throw new NotFoundException(nameof(Parent), existingId);
                parentId = parent.Id;
            }
            else
            {
                var parent = new Parent
                {
                    TenantId = tenantId,
                    FirstName = link.FirstName!.Trim(),
                    LastName = link.LastName!.Trim(),
                    PhoneNumber = link.PhoneNumber,
                    Email = link.Email?.Trim().ToLowerInvariant()
                };
                await parents.AddAsync(parent, ct);
                parentId = parent.Id;
            }

            // Ignore a parent listed twice in the same request (the unique {StudentId,ParentId}
            // index would otherwise reject the save).
            if (!linked.Add(parentId)) continue;
            await parentLinks.AddAsync(new StudentParent
            {
                TenantId = tenantId,
                StudentId = student.Id,
                ParentId = parentId,
                RelationshipType = link.RelationshipType,
                IsPrimaryContact = link.IsPrimaryContact
            }, ct);
        }
    }

    private async Task<bool> SendCredentialsWhatsAppAsync(
        Tenant tenant, Student student, string email, string password, CancellationToken ct)
    {
        var digits = WhatsAppLink.TryNormalize(student.PhoneNumber, appOptions.Value.DefaultPhoneCountryCode);
        if (digits is null) return false;

        var url = appOptions.Value.PublicWebUrl.TrimEnd('/');
        var text =
            $"🏫 {MessageBranding.Signature(MessageBranding.CenterName(tenant.Name, tenant.NameAr))}\n" +
            $"{student.FullName}\n\n" +
            "Your student account is ready / تم إنشاء حساب الطالب\n\n" +
            $"Login / تسجيل الدخول: {url}/login\n" +
            $"Email / البريد الإلكتروني: {email}\n" +
            $"Password / كلمة المرور: {password}\n\n" +
            "Please change your password after your first login.\n" +
            "يرجى تغيير كلمة المرور بعد أول تسجيل دخول.";
        try
        {
            // Center instance first (via the center's chosen gateway), server fallback
            // second — the route reproduces the historical branch exactly.
            var route = whatsAppResolver.Resolve(tenant.WhatsAppGateway,
                tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, tenant.NexusWaInstanceId);
            return await route.SendAsync(digits, text, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send student credentials over WhatsApp for {StudentId}", student.Id);
            return false;
        }
    }

    /// <summary>
    /// The phone number as a password: digits only (Arabic-Indic digits folded to ASCII), so
    /// "0101 234-5678", "01012345678" and "٠١٠١٢٣٤٥٦٧٨" all yield what the student would
    /// naturally type. Anything under 8 digits is refused — that is not a phone number, and it
    /// would make a trivially guessable login.
    /// </summary>
    public static string? PasswordFromPhone(string? phone)
    {
        var digits = new string((phone ?? string.Empty)
            .Select(WhatsAppLink.FoldDigit)
            .Where(char.IsAsciiDigit)
            .ToArray());
        return digits.Length >= 8 ? digits : null;
    }

    /// <summary>ASCII local-part from the English names (letters/digits only, lowercased);
    /// falls back to "student" if the names carry no Latin characters. Shared with the
    /// registration-link signup flow, which provisions logins the same way.</summary>
    internal static string BuildEmailLocalPart(string first, string last)
    {
        var local = new string((first + last).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return string.IsNullOrEmpty(local) ? "student" : local;
    }

    /// <summary>
    /// Next free "{localBase}{n}@{domain}". Reads the numbers already taken in ONE query rather
    /// than probing candidates one at a time: a center with 300 existing "mohamedali" students
    /// would otherwise cost 300 round trips for a single new student, and a roster import creates
    /// many same-named students in a row. The caller's duplicate-key retry remains the backstop
    /// for the check-then-act race against the global unique index.
    /// </summary>
    internal static async Task<string> GenerateUniqueEmailAsync(
        IRepository<User> users, string localBase, string domain, CancellationToken ct)
    {
        var suffix = $"@{domain}";
        // Soft-deleted logins (e.g. a rejected signup) still hold their email in the global
        // unique index, so they must count as taken or every retry would pick the same number.
        var taken = await users.Query().IgnoreQueryFilters()
            .Where(u => u.Email != null && u.Email.StartsWith(localBase) && u.Email.EndsWith(suffix))
            .Select(u => u.Email!)
            .ToListAsync(ct);

        var highest = 0;
        foreach (var email in taken)
        {
            // "mohamedali12@center.app" -> "12". A near-miss such as
            // "mohamedalix1@…" also passes the SQL filter and simply fails to parse.
            var middle = email[localBase.Length..^suffix.Length];
            if (int.TryParse(middle, out var n) && n > highest) highest = n;
        }

        return $"{localBase}{highest + 1}{suffix}";
    }

    internal static string GenerateTempPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I/O
        const string lower = "abcdefghijkmnpqrstuvwxyz"; // no l
        const string digits = "23456789";                // no 0/1
        const string symbols = "!@#$%*";
        var all = upper + lower + digits + symbols;

        // Guarantee one of each class, then fill to length 12 from the full set, then shuffle —
        // so the result always satisfies letter+digit password policies.
        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
        };
        while (chars.Count < 12)
            chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);

        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

    internal static StudentDto ToDto(Student s) => new(
        s.Id, s.FirstName, s.LastName, s.FirstNameAr, s.LastNameAr, s.FullName, s.FullNameAr, s.GradeLevel, s.PhoneNumber,
        s.DateOfBirth, s.Gender, s.Notes, s.ExternalCode, s.IsActive, s.EnrollmentDateUtc, s.IsOnlineOnly);
}
