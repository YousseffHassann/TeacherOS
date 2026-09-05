using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Tenancy;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Students;

public interface IStudentQrCodeService
{
    /// <summary>Returns the student's QR pass for the current month, creating it if the month rolled over.</summary>
    Task<StudentQrCodeDto> GetOrCreateCurrentAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Revokes the current month's code and issues a fresh one (e.g. if a card leaked).</summary>
    Task<StudentQrCodeDto> RegenerateAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Validates a scanned QR token and resolves the student (for attendance check-in).</summary>
    Task<QrCheckinResult> ValidateTokenAsync(string token, CancellationToken ct = default);

    /// <summary>Every printable pass in the center (or in one group) for the current month, with
    /// the center name and logo, ready for a bulk card print. Students without a pass for
    /// this month get one minted in the same call, exactly as the single-student read does.</summary>
    Task<StudentQrCardSheetDto> GetOrCreateCardSheetAsync(Guid? groupId = null, CancellationToken ct = default);
}

/// <summary>
/// Monthly-rotating student QR passes. Validity is bound to the calendar month, so
/// renewal is automatic and lazy: the first request in a new month mints a new token
/// and every previously issued token is already outside its validity window.
/// </summary>
public sealed class StudentQrCodeService(
    IRepository<Student> students,
    IRepository<StudentQrCode> qrCodes,
    IRepository<Group> groups,
    IUnitOfWork unitOfWork,
    IQrCodeImageGenerator qrImageGenerator,
    IPaymentService payments,
    ICenterBrandingService centerBranding,
    IClock clock) : IStudentQrCodeService
{
    /// <summary>Payload prefix so scanners can recognize TeacherOS codes; versioned for future formats.</summary>
    public const string PayloadPrefix = "TOSQR1:";

    public async Task<StudentQrCodeDto> GetOrCreateCurrentAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        EnsureNotOnlineOnly(student);

        var now = clock.UtcNow;
        var current = await qrCodes.Query()
            .Where(q => q.StudentId == studentId
                        && q.PeriodYear == now.Year
                        && q.PeriodMonth == now.Month
                        && !q.IsRevoked)
            .FirstOrDefaultAsync(ct);

        if (current is null)
        {
            current = await IssueAsync(student, now, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }

        return await ToDtoAsync(student, current, ct);
    }

    public async Task<StudentQrCodeDto> RegenerateAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        EnsureNotOnlineOnly(student);

        var now = clock.UtcNow;
        var actives = await qrCodes.Query()
            .Where(q => q.StudentId == studentId && !q.IsRevoked && q.ValidToUtc > now)
            .ToListAsync(ct);
        foreach (var code in actives)
            code.IsRevoked = true;

        var fresh = await IssueAsync(student, now, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await ToDtoAsync(student, fresh, ct);
    }

    public async Task<QrCheckinResult> ValidateTokenAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new QrCheckinResult(false, ValidationMessages.L(
                "Empty QR payload.", "كود QR فارغ."), null, null, null, null);

        // Accept both the raw token and the full scanned payload with prefix.
        if (token.StartsWith(PayloadPrefix, StringComparison.Ordinal))
            token = token[PayloadPrefix.Length..];

        var code = await qrCodes.Query()
            .Include(q => q.Student)
            .FirstOrDefaultAsync(q => q.Token == token, ct);

        if (code?.Student is null)
            return new QrCheckinResult(false, ValidationMessages.L(
                "Unknown QR code.", "كود QR غير معروف."), null, null, null, null);
        if (code.IsRevoked)
            return new QrCheckinResult(false, ValidationMessages.L(
                "QR code has been revoked.", "تم إلغاء هذا الكود."), null, null, null, null);
        if (!code.IsValidAt(clock.UtcNow))
            return new QrCheckinResult(false, ValidationMessages.L(
                "QR code has expired. Ask for the renewed monthly code.",
                "انتهت صلاحية الكود. اطلب الكود الشهري الجديد."), null, null, null, null);
        if (!code.Student.IsActive)
            return new QrCheckinResult(false, ValidationMessages.L(
                "Student is inactive.", "الطالب غير نشط."), null, null, null, null);
        // A leftover pass from before the student was switched to online-only stays dead.
        if (code.Student.IsOnlineOnly)
            return new QrCheckinResult(false, ValidationMessages.L(
                "Online-only student — no entry pass.", "طالب أونلاين فقط — لا توجد بطاقة دخول."),
                null, null, null, null);

        // Payment gate: the token stays as-is, but scanning is refused while fees
        // are more than a month behind — and works again the moment a payment lands.
        if (!await payments.IsPaymentCurrentAsync(code.StudentId, ct))
            return new QrCheckinResult(false, ValidationMessages.L(
                "Payment overdue — the pass is suspended until the fees are settled.",
                "المصاريف متأخرة — البطاقة موقوفة حتى السداد."),
                code.StudentId, code.Student.FullName, code.Student.FullNameAr, code.Student.GradeLevel);

        return new QrCheckinResult(true, null, code.StudentId, code.Student.FullName, code.Student.FullNameAr, code.Student.GradeLevel);
    }

    public async Task<StudentQrCardSheetDto> GetOrCreateCardSheetAsync(
        Guid? groupId = null, CancellationToken ct = default)
    {
        var now = clock.UtcNow;

        // Only students who actually walk through the door get a card: active, approved
        // (pending signups live on the approvals page) and not online-only (no entry pass).
        var roster = students.Query()
            .Where(s => s.IsActive
                        && !s.IsOnlineOnly
                        && s.RegistrationStatus == StudentRegistrationStatus.Approved);

        if (groupId is { } gid)
        {
            // GroupStudent is not tenant-owned: the tenant-filtered group lookup is the authorization.
            if (!await groups.Query().AnyAsync(g => g.Id == gid, ct))
                throw new NotFoundException(nameof(Group), gid);

            var enrolled = groups.Query()
                .Where(g => g.Id == gid)
                .SelectMany(g => g.Enrollments)
                .Where(e => e.Status == GroupStudentStatus.Active)
                .Select(e => e.StudentId);
            roster = roster.Where(s => enrolled.Contains(s.Id));
        }

        var studentsToPrint = await roster
            .OrderBy(s => s.FirstName).ThenBy(s => s.LastName)
            .ToListAsync(ct);

        // One query for every existing pass of the month instead of one per student.
        var ids = studentsToPrint.Select(s => s.Id).ToList();
        var existing = await qrCodes.Query()
            .Where(q => ids.Contains(q.StudentId)
                        && q.PeriodYear == now.Year
                        && q.PeriodMonth == now.Month
                        && !q.IsRevoked)
            .ToListAsync(ct);
        var currentByStudent = existing
            .GroupBy(q => q.StudentId)
            .ToDictionary(g => g.Key, g => g.First());

        var minted = false;
        var cards = new List<StudentQrCardDto>(studentsToPrint.Count);
        foreach (var student in studentsToPrint)
        {
            if (!currentByStudent.TryGetValue(student.Id, out var code))
            {
                code = await IssueAsync(student, now, ct);
                minted = true;
            }

            cards.Add(new StudentQrCardDto(
                student.Id, student.FullName, student.FullNameAr, student.GradeLevel, code.Token,
                Convert.ToBase64String(qrImageGenerator.GeneratePng(PayloadPrefix + code.Token))));
        }

        if (minted)
            await unitOfWork.SaveChangesAsync(ct);

        var branding = await centerBranding.GetAsync(ct);
        var periodStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return new StudentQrCardSheetDto(
            branding.CenterName, branding.CenterNameAr, branding.LogoDataUrl,
            now.Year, now.Month, periodStart, periodStart.AddMonths(1), cards);
    }

    /// <summary>Online-only students never get an entry pass — reads must not mint one.</summary>
    private static void EnsureNotOnlineOnly(Student student)
    {
        if (student.IsOnlineOnly)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Online-only students have no entry pass.",
                "طلاب الأونلاين ليس لديهم بطاقة دخول."));
    }

    private async Task<StudentQrCode> IssueAsync(Student student, DateTime utcNow, CancellationToken ct)
    {
        var periodStart = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var code = new StudentQrCode
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            Token = TokenGenerator.CreateUrlSafeToken(32),
            PeriodYear = utcNow.Year,
            PeriodMonth = utcNow.Month,
            ValidFromUtc = periodStart,
            ValidToUtc = periodStart.AddMonths(1),
            CreatedAtUtc = utcNow
        };
        await qrCodes.AddAsync(code, ct);
        return code;
    }

    private async Task<StudentQrCodeDto> ToDtoAsync(Student student, StudentQrCode code, CancellationToken ct)
    {
        var png = qrImageGenerator.GeneratePng(PayloadPrefix + code.Token);
        return new StudentQrCodeDto(
            student.Id, student.FullName, student.FullNameAr, code.Token,
            code.PeriodYear, code.PeriodMonth, code.ValidFromUtc, code.ValidToUtc,
            Convert.ToBase64String(png),
            await payments.IsPaymentCurrentAsync(student.Id, ct));
    }
}
