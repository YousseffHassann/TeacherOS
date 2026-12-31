using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Lessons;

/// <summary>A lesson sold on its own, as the student's store shows it: enough to decide, nothing to watch.</summary>
public sealed record LessonOfferDto(
    Guid LessonId,
    string Title,
    string? Topic,
    string? Description,
    string CourseTitle,
    DateTime? LessonDateUtc,
    decimal Price,
    string CurrencyCode,
    int? AccessDays,
    int VideoCount,
    int FileCount,
    bool HasPoster,
    string? PosterUrl,
    // True when the lesson belongs to one of the student's own courses (a purchase-only lesson
    // of their group): the store lists those first.
    bool InMyCourses,
    bool IsOwned,
    DateTime? AccessExpiresAtUtc,
    bool CanPayOnline);

public sealed record RedeemLessonCodeRequest(string Code);

public sealed record RedeemLessonCodeResultDto(Guid LessonId, string LessonTitle, DateTime? AccessExpiresAtUtc);

public interface ILessonStoreService
{
    /// <summary>Lessons the student can enroll in: sold on their own, published, not already theirs,
    /// and for their grade when both the student and the course name one.</summary>
    Task<IReadOnlyList<LessonOfferDto>> GetOffersAsync(CancellationToken ct = default);
    /// <summary>One lesson's offer, for the enroll page — also when the student already owns it.</summary>
    Task<LessonOfferDto> GetOfferAsync(Guid lessonId, CancellationToken ct = default);
    /// <summary>Enrolls the signed-in student in the lesson an unlock code belongs to.</summary>
    Task<RedeemLessonCodeResultDto> RedeemCodeAsync(RedeemLessonCodeRequest request, CancellationToken ct = default);
}

/// <summary>
/// The student side of selling lessons one by one: browsing what is on offer and redeeming the
/// unlock codes a center sells at the desk. Paying online goes through
/// <see cref="IOnlinePaymentService.CreateLessonCheckoutAsync"/>.
/// </summary>
public sealed class LessonStoreService(
    IRepository<Student> students,
    IRepository<Lesson> lessons,
    IRepository<LessonCode> codes,
    IRepository<LessonEnrollment> enrollments,
    ILessonEntitlements entitlements,
    IOnlinePaymentOptions onlinePayments,
    ISignedImageUrls imageUrls,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<RedeemLessonCodeRequest> redeemValidator) : ILessonStoreService
{
    public async Task<IReadOnlyList<LessonOfferDto>> GetOffersAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive) return [];

        var scope = await entitlements.ScopeOfAsync(student.Id, ct);
        IReadOnlyCollection<Guid> ownedIds = scope.OwnedLessonIds;
        var grade = student.GradeLevel;

        var ids = await OffersQuery()
            .Where(l => !ownedIds.Contains(l.Id))
            .Where(l => grade == null || l.Course!.GradeLevel == null || l.Course.GradeLevel == grade)
            .Select(l => l.Id)
            .ToListAsync(ct);
        return await ToDtosAsync(ids, scope, student.IsOnlineOnly, ct);
    }

    public async Task<LessonOfferDto> GetOfferAsync(Guid lessonId, CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var scope = await entitlements.ScopeOfAsync(student.Id, ct);
        var ids = await OffersQuery().Where(l => l.Id == lessonId).Select(l => l.Id).ToListAsync(ct);
        return (await ToDtosAsync(ids, scope, student.IsOnlineOnly, ct, keepOpen: true)).FirstOrDefault()
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
    }

    public async Task<RedeemLessonCodeResultDto> RedeemCodeAsync(RedeemLessonCodeRequest request, CancellationToken ct = default)
    {
        await redeemValidator.ValidateAndThrowAsync(request, ct);
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.", "حسابك غير نشط — تواصل مع السنتر."));

        var normalized = LessonCodes.Normalize(request.Code);
        var code = await codes.Query()
            .Include(c => c.Lesson)
            .FirstOrDefaultAsync(c => c.Code == normalized, ct);
        if (code?.Lesson is not { IsPublished: true } lesson)
            throw new ConflictException(ValidationMessages.L(
                "This code is not valid. Check it and try again.", "هذا الكود غير صحيح. راجعه وحاول مرة أخرى."));
        if (code.RedeemedAtUtc is not null)
            throw new ConflictException(code.RedeemedByStudentId == student.Id
                ? ValidationMessages.L("You already used this code.", "لقد استخدمت هذا الكود من قبل.")
                : ValidationMessages.L("This code was already used.", "هذا الكود مستخدم من قبل."));

        var now = clock.UtcNow;
        var enrollment = await enrollments.Query()
            .FirstOrDefaultAsync(e => e.LessonId == lesson.Id && e.StudentId == student.Id, ct);
        // A code is worth a fresh window; spending one on a lesson that is already theirs for
        // good would waste a card someone paid for.
        if (enrollment is not null && enrollment.IsActiveAt(now) && enrollment.ExpiresAtUtc is null)
            throw new ConflictException(ValidationMessages.L(
                "You are already enrolled in this lesson — keep the code for someone else.",
                "أنت مشترك في هذه الحصة بالفعل — احتفظ بالكود لغيرك."));
        if (enrollment is null)
        {
            enrollment = new LessonEnrollment { TenantId = lesson.TenantId, LessonId = lesson.Id, StudentId = student.Id };
            enrollment.Grant(LessonEnrollmentSource.Code, lesson.AccessDays, now);
            await enrollments.AddAsync(enrollment, ct);
        }
        else
        {
            enrollment.Grant(LessonEnrollmentSource.Code, lesson.AccessDays, now);
        }
        enrollment.LessonCodeId = code.Id;
        code.RedeemedAtUtc = now;
        code.RedeemedByStudentId = student.Id;

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Someone redeemed the same card a moment earlier (RedeemedAtUtc is a concurrency token).
            throw new ConflictException(ValidationMessages.L("This code was already used.", "هذا الكود مستخدم من قبل."));
        }
        return new RedeemLessonCodeResultDto(lesson.Id, lesson.Title, enrollment.ExpiresAtUtc);
    }

    /// <summary>Published lessons on sale at a price.</summary>
    private IQueryable<Lesson> OffersQuery() =>
        lessons.Query().Where(l => l.IsPublished && l.AccessMode != LessonAccessMode.Groups && l.Price > 0);

    /// <summary>
    /// The offers for <paramref name="ids"/>. A groups-or-purchase lesson the student already
    /// reaches through a group is dropped (they have it), unless <paramref name="keepOpen"/>
    /// asks for that one lesson by id. Prices are the ones this student pays (online-only or center).
    /// </summary>
    private async Task<List<LessonOfferDto>> ToDtosAsync(
        List<Guid> ids, LessonScope scope, bool onlineOnly, CancellationToken ct, bool keepOpen = false)
    {
        if (ids.Count == 0) return [];
        IReadOnlyCollection<Guid> groupIds = scope.GroupIds;
        IReadOnlyCollection<Guid> courseIds = scope.CourseIds;

        var rows = await lessons.Query()
            .Where(l => ids.Contains(l.Id))
            .Select(l => new
            {
                l.Id, l.Title, l.Topic, l.Description, CourseTitle = l.Course!.Title, l.LessonDateUtc,
                Price = (onlineOnly && l.OnlinePrice != null ? l.OnlinePrice : l.Price) ?? 0, l.AccessDays, l.AccessMode, l.PosterStoragePath,
                SortKey = l.LessonDateUtc ?? l.CreatedAtUtc,
                Videos = l.Resources.Count(r => r.ResourceType == LessonResourceType.Video),
                Files = l.Resources.Count(r => r.ResourceType != LessonResourceType.Video)
            })
            .ToListAsync(ct);
        var reached = (await lessons.Query()
            .Where(l => ids.Contains(l.Id))
            .Where(LessonAudience.ReachesGroups(groupIds, courseIds))
            .Select(l => l.Id)
            .ToListAsync(ct)).ToHashSet();
        var canPayOnline = await onlinePayments.IsConfiguredAsync(ct);

        return rows
            .Where(r => keepOpen || !(r.AccessMode == LessonAccessMode.GroupsOrPurchase && reached.Contains(r.Id)))
            .OrderByDescending(r => reached.Contains(r.Id)).ThenByDescending(r => r.SortKey)
            .Select(r => new LessonOfferDto(
                r.Id, r.Title, r.Topic, r.Description, r.CourseTitle, r.LessonDateUtc,
                r.Price, "EGP", r.AccessDays, r.Videos, r.Files,
                r.PosterStoragePath != null, imageUrls.LessonPoster(r.Id, r.PosterStoragePath),
                reached.Contains(r.Id),
                scope.Owned.ContainsKey(r.Id), scope.Owned.GetValueOrDefault(r.Id),
                canPayOnline))
            .ToList();
    }

    private async Task<Student> RequireStudentAsync(CancellationToken ct) =>
        await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
        ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));
}

/// <summary>The printed unlock codes: an alphabet without look-alikes (no 0/O, 1/I/L) and
/// typing-friendly normalization, so a code read off a card works however it is typed.</summary>
public static class LessonCodes
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Length = 10;

    /// <summary>Upper-cases, drops spaces and dashes, and folds Arabic-Indic digits.</summary>
    public static string Normalize(string? code) =>
        new((code ?? "")
            .Select(WhatsAppLink.FoldDigit)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

    /// <summary>A fresh random code (about 10^15 possibilities, so guessing one is hopeless).</summary>
    public static string Generate() =>
        new(Enumerable.Range(0, Length)
            .Select(_ => Alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(Alphabet.Length)])
            .ToArray());

    /// <summary>"ABCDE-FGHJK", the way it is printed.</summary>
    public static string Format(string code) =>
        code.Length == Length ? $"{code[..5]}-{code[5..]}" : code;
}

public sealed class RedeemLessonCodeRequestValidator : AbstractValidator<RedeemLessonCodeRequest>
{
    public RedeemLessonCodeRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(40)
            .Must(c => LessonCodes.Normalize(c).Length == LessonCodes.Length)
            .WithMessage(_ => ValidationMessages.L(
                "Enter the 10-character code exactly as printed on the card.",
                "اكتب الكود المكوّن من 10 خانات كما هو مطبوع على الكارت."));
    }
}
