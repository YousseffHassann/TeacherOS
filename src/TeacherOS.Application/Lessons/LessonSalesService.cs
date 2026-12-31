using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Lessons;

/// <summary>Price is what center students pay; OnlinePrice, when set, is what online-only students pay instead.</summary>
public sealed record UpdateLessonSaleRequest(LessonAccessMode AccessMode, decimal? Price, int? AccessDays, decimal? OnlinePrice = null);

public sealed record LessonBuyerDto(
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    string? StudentCode,
    LessonEnrollmentSource Source,
    decimal? AmountPaid,
    DateTime EnrolledAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime? RevokedAtUtc,
    bool IsActive,
    bool IsOnlineOnly = false);

public sealed record LessonSalesDto(
    Guid LessonId,
    LessonAccessMode AccessMode,
    decimal? Price,
    int? AccessDays,
    string CurrencyCode,
    bool CanSellOnline,
    int ActiveCount,
    // Net money taken for this lesson (online and at the desk, refunds deducted).
    decimal Revenue,
    int CodesTotal,
    int CodesRedeemed,
    IReadOnlyList<LessonBuyerDto> Buyers,
    decimal? OnlinePrice = null);

/// <summary>Staff enrollment, e.g. after cash at the desk. An amount records the payment too
/// (as lesson revenue, never tuition); no amount is a free enrollment.</summary>
public sealed record EnrollInLessonRequest(Guid StudentId, decimal? AmountPaid, string? PaymentMethod);

public sealed record GenerateLessonCodesRequest(int Count, string? Label);

public sealed record LessonCodeDto(
    Guid Id,
    string Code,
    string? Label,
    DateTime CreatedAtUtc,
    DateTime? RedeemedAtUtc,
    string? RedeemedByName,
    string? RedeemedByNameAr);

public interface ILessonSalesService
{
    Task<LessonSalesDto> GetAsync(Guid lessonId, CancellationToken ct = default);
    Task<LessonSalesDto> UpdateAsync(Guid lessonId, UpdateLessonSaleRequest request, CancellationToken ct = default);
    Task<LessonSalesDto> EnrollAsync(Guid lessonId, EnrollInLessonRequest request, CancellationToken ct = default);
    /// <summary>Withdraws access (the row stays as history; any refund is settled by hand).</summary>
    Task<LessonSalesDto> RevokeAsync(Guid lessonId, Guid enrollmentId, CancellationToken ct = default);
    Task<IReadOnlyList<LessonCodeDto>> GetCodesAsync(Guid lessonId, CancellationToken ct = default);
    Task<IReadOnlyList<LessonCodeDto>> GenerateCodesAsync(Guid lessonId, GenerateLessonCodesRequest request, CancellationToken ct = default);
    /// <summary>Voids an unused code, e.g. a lost card.</summary>
    Task DeleteCodeAsync(Guid lessonId, Guid codeId, CancellationToken ct = default);
}

/// <summary>
/// The staff side of selling a lesson as a course of its own: its price and access window, who
/// enrolled and how, enrolling a student by hand, and the batches of printed unlock codes.
/// </summary>
public sealed class LessonSalesService(
    IRepository<Lesson> lessons,
    IRepository<LessonEnrollment> enrollments,
    IRepository<LessonCode> codes,
    IRepository<Student> students,
    IRepository<PaymentTransaction> transactions,
    IOnlinePaymentOptions onlinePayments,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<UpdateLessonSaleRequest> updateValidator,
    IValidator<EnrollInLessonRequest> enrollValidator,
    IValidator<GenerateLessonCodesRequest> codesValidator) : ILessonSalesService
{
    public const int MaxCodesPerBatch = 500;

    public async Task<LessonSalesDto> GetAsync(Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await RequireLessonAsync(lessonId, ct);
        var now = clock.UtcNow;

        var buyers = await enrollments.Query()
            .Where(e => e.LessonId == lessonId)
            .OrderByDescending(e => e.EnrolledAtUtc)
            .Select(e => new LessonBuyerDto(
                e.Id, e.StudentId,
                e.Student!.FirstName + " " + e.Student.LastName,
                e.Student.FirstNameAr + " " + e.Student.LastNameAr,
                e.Student.ExternalCode,
                e.Source, e.AmountPaid, e.EnrolledAtUtc, e.ExpiresAtUtc, e.RevokedAtUtc,
                e.RevokedAtUtc == null && (e.ExpiresAtUtc == null || e.ExpiresAtUtc > now),
                e.Student.IsOnlineOnly))
            .ToListAsync(ct);
        var revenue = await transactions.Query()
            .Where(t => t.LessonId == lessonId)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        var lessonCodes = codes.Query().Where(c => c.LessonId == lessonId);
        var codesTotal = await lessonCodes.CountAsync(ct);
        var codesRedeemed = await lessonCodes.CountAsync(c => c.RedeemedAtUtc != null, ct);

        return new LessonSalesDto(
            lesson.Id, lesson.AccessMode, lesson.Price, lesson.AccessDays, "EGP",
            await onlinePayments.IsConfiguredAsync(ct),
            buyers.Count(b => b.IsActive), revenue,
            codesTotal, codesRedeemed,
            buyers.Select(b => b with { StudentNameAr = NullIfBlank(b.StudentNameAr) }).ToList(),
            lesson.OnlinePrice);
    }

    public async Task<LessonSalesDto> UpdateAsync(Guid lessonId, UpdateLessonSaleRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);
        var lesson = await RequireLessonAsync(lessonId, ct);
        lesson.AccessMode = request.AccessMode;
        // Kept when selling is switched off, so switching it back on restores the last price.
        if (request.Price is { } price)
        {
            lesson.Price = decimal.Round(price, 2);
            // Travels with the price: cleared, everyone pays the same.
            lesson.OnlinePrice = request.OnlinePrice is { } online ? decimal.Round(online, 2) : null;
        }
        lesson.AccessDays = request.AccessDays;
        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(lessonId, ct);
    }

    public async Task<LessonSalesDto> EnrollAsync(Guid lessonId, EnrollInLessonRequest request, CancellationToken ct = default)
    {
        await enrollValidator.ValidateAndThrowAsync(request, ct);
        var lesson = await RequireLessonAsync(lessonId, ct);
        var student = await students.GetByIdAsync(request.StudentId, ct)
            ?? throw new NotFoundException(nameof(Student), request.StudentId);
        // A platform admin sees every center, so the tenant filter alone does not keep them apart.
        if (student.TenantId != lesson.TenantId)
            throw new NotFoundException(nameof(Student), request.StudentId);

        var now = clock.UtcNow;
        var enrollment = await enrollments.Query()
            .FirstOrDefaultAsync(e => e.LessonId == lessonId && e.StudentId == student.Id, ct);
        var isNew = enrollment is null;
        enrollment ??= new LessonEnrollment { TenantId = lesson.TenantId, LessonId = lessonId, StudentId = student.Id };
        enrollment.Grant(LessonEnrollmentSource.Staff, lesson.AccessDays, now);

        if (request.AmountPaid is > 0 and var amount)
        {
            // Lesson revenue, kept out of tuition balances by its LessonId.
            var payment = new PaymentTransaction
            {
                TenantId = lesson.TenantId,
                StudentId = student.Id,
                LessonId = lessonId,
                Amount = decimal.Round(amount, 2),
                CurrencyCode = "EGP",
                PaymentDateUtc = now,
                PaymentMethod = string.IsNullOrWhiteSpace(request.PaymentMethod) ? "Cash" : request.PaymentMethod.Trim(),
                Notes = $"Lesson: {lesson.Title}"
            };
            await transactions.AddAsync(payment, ct);
            enrollment.AmountPaid = payment.Amount;
            enrollment.PaymentTransactionId = payment.Id;
        }

        // Child rows with client-generated keys: add explicitly, or EF treats them as updates.
        if (isNew) await enrollments.AddAsync(enrollment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(lessonId, ct);
    }

    public async Task<LessonSalesDto> RevokeAsync(Guid lessonId, Guid enrollmentId, CancellationToken ct = default)
    {
        var enrollment = await enrollments.Query()
            .FirstOrDefaultAsync(e => e.Id == enrollmentId && e.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonEnrollment), enrollmentId);
        enrollment.RevokedAtUtc ??= clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(lessonId, ct);
    }

    public async Task<IReadOnlyList<LessonCodeDto>> GetCodesAsync(Guid lessonId, CancellationToken ct = default)
    {
        await RequireLessonAsync(lessonId, ct);
        var rows = await codes.Query()
            .Where(c => c.LessonId == lessonId)
            .OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Code)
            .Select(c => new LessonCodeDto(
                c.Id, c.Code, c.Label, c.CreatedAtUtc, c.RedeemedAtUtc,
                c.RedeemedBy != null ? c.RedeemedBy.FirstName + " " + c.RedeemedBy.LastName : null,
                c.RedeemedBy != null ? c.RedeemedBy.FirstNameAr + " " + c.RedeemedBy.LastNameAr : null))
            .ToListAsync(ct);
        return rows.Select(Present).ToList();
    }

    public async Task<IReadOnlyList<LessonCodeDto>> GenerateCodesAsync(
        Guid lessonId, GenerateLessonCodesRequest request, CancellationToken ct = default)
    {
        await codesValidator.ValidateAndThrowAsync(request, ct);
        var lesson = await RequireLessonAsync(lessonId, ct);

        // Codes are unique per center; a collision is astronomically rare, but drawn again if it happens.
        var fresh = new HashSet<string>();
        while (fresh.Count < request.Count)
        {
            while (fresh.Count < request.Count) fresh.Add(LessonCodes.Generate());
            var batch = fresh.ToList();
            var taken = await codes.Query().Where(c => batch.Contains(c.Code)).Select(c => c.Code).ToListAsync(ct);
            fresh.ExceptWith(taken);
        }

        var label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim();
        var created = fresh.Select(code => new LessonCode
        {
            TenantId = lesson.TenantId, LessonId = lessonId, Code = code, Label = label
        }).ToList();
        foreach (var code in created) await codes.AddAsync(code, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return created
            .OrderBy(c => c.Code)
            .Select(c => Present(new LessonCodeDto(c.Id, c.Code, c.Label, c.CreatedAtUtc, null, null, null)))
            .ToList();
    }

    public async Task DeleteCodeAsync(Guid lessonId, Guid codeId, CancellationToken ct = default)
    {
        var code = await codes.Query().FirstOrDefaultAsync(c => c.Id == codeId && c.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonCode), codeId);
        if (code.RedeemedAtUtc is not null)
            throw new ConflictException(ValidationMessages.L(
                "A used code cannot be deleted — revoke the student's enrollment instead.",
                "لا يمكن حذف كود مستخدم — ألغِ اشتراك الطالب بدلًا من ذلك."));
        codes.Remove(code);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<Lesson> RequireLessonAsync(Guid lessonId, CancellationToken ct) =>
        await lessons.GetByIdAsync(lessonId, ct) ?? throw new NotFoundException(nameof(Lesson), lessonId);

    private static LessonCodeDto Present(LessonCodeDto c) => c with
    {
        Code = LessonCodes.Format(c.Code),
        RedeemedByNameAr = NullIfBlank(c.RedeemedByNameAr)
    };

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class UpdateLessonSaleRequestValidator : AbstractValidator<UpdateLessonSaleRequest>
{
    public UpdateLessonSaleRequestValidator()
    {
        RuleFor(x => x.AccessMode).IsInEnum();
        RuleFor(x => x.Price)
            .NotNull().GreaterThan(0)
            .When(x => x.AccessMode != LessonAccessMode.Groups)
            .WithMessage(_ => ValidationMessages.L("Set a price to sell this lesson.", "حدّد سعرًا لبيع هذه الحصة."));
        RuleFor(x => x.Price).LessThanOrEqualTo(1_000_000).When(x => x.Price is not null);
        RuleFor(x => x.OnlinePrice).GreaterThan(0).LessThanOrEqualTo(1_000_000).When(x => x.OnlinePrice is not null);
        RuleFor(x => x.AccessDays).InclusiveBetween(1, 3650).When(x => x.AccessDays is not null);
    }
}

public sealed class EnrollInLessonRequestValidator : AbstractValidator<EnrollInLessonRequest>
{
    public EnrollInLessonRequestValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.AmountPaid).InclusiveBetween(0, 1_000_000).When(x => x.AmountPaid is not null);
        RuleFor(x => x.PaymentMethod).MaximumLength(50);
    }
}

public sealed class GenerateLessonCodesRequestValidator : AbstractValidator<GenerateLessonCodesRequest>
{
    public GenerateLessonCodesRequestValidator()
    {
        RuleFor(x => x.Count).InclusiveBetween(1, LessonSalesService.MaxCodesPerBatch);
        RuleFor(x => x.Label).MaximumLength(100);
    }
}
