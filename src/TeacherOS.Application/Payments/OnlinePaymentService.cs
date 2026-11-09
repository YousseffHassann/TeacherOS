using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Payments;

public sealed record PayableContextDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    decimal OutstandingBalance,
    string CurrencyCode,
    bool CanPayOnline);

/// <summary>Payer-initiated online checkout. There is deliberately NO amount field — the server
/// always charges the whole outstanding balance, so a payer can never set or shrink the charge.</summary>
public sealed record CreateCheckoutRequest(Guid? StudentId, bool ConsentAcknowledged);

/// <summary>Enroll in one lesson sold on its own. Again no amount: the lesson's own price is charged.</summary>
public sealed record CreateLessonCheckoutRequest(Guid LessonId, Guid? StudentId, bool ConsentAcknowledged);

public sealed record PaymentInitiationDto(
    string Reference,
    string CheckoutUrl,
    decimal Amount,
    string CurrencyCode,
    string Status,
    DateTime ExpiresAtUtc);

public sealed record PaymentStatusDto(
    string Reference,
    string Status,
    decimal Amount,
    string CurrencyCode,
    DateTime? PaidAtUtc,
    // Set when the payment enrolls the student in one lesson, so the return page can open it.
    Guid? LessonId = null);

/// <summary>Payer-facing payment overview: live status plus the recorded transactions, so a
/// student/parent can see what is owed and what has already been paid — not just pay.</summary>
public sealed record PayerPaymentsDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    decimal ExpectedTotal,
    decimal PaidTotal,
    decimal OutstandingBalance,
    string Status, // Paid | Partial | Unpaid | NoPlan
    string CurrencyCode,
    bool CanPayOnline,
    IReadOnlyList<SubscriptionStatusDto> Subscriptions,
    IReadOnlyList<PaymentTransactionDto> Transactions);

/// <summary>
/// Payer-facing online payment (parent/student portal + teacher pay-link). The amount is ALWAYS
/// computed server-side from the student's live balance, and every entry point runs through
/// <c>ResolveAndAuthorizePayerAsync</c>: a Student pays only for itself, a Parent only for a linked
/// child, a Teacher/CenterAdmin for any student in their own tenant, and a PlatformAdmin never
/// (it bypasses the tenant filter, so it must not touch a tenant's payment data). See §9.6/§9.7.
/// </summary>
public interface IOnlinePaymentService
{
    Task<PayableContextDto> GetPayableContextAsync(Guid? studentId, CancellationToken ct = default);
    Task<PaymentInitiationDto> CreateCheckoutAsync(CreateCheckoutRequest request, CancellationToken ct = default);
    /// <summary>Checkout for one lesson sold on its own; the verified payment enrolls the student in it.</summary>
    Task<PaymentInitiationDto> CreateLessonCheckoutAsync(CreateLessonCheckoutRequest request, CancellationToken ct = default);
    Task<PaymentStatusDto> GetStatusAsync(string reference, CancellationToken ct = default);
    /// <summary>Status + per-subscription breakdown + transaction history for the payer's student,
    /// behind the same payer-authorization gate as the checkout endpoints.</summary>
    Task<PayerPaymentsDto> GetPayerPaymentsAsync(Guid? studentId, CancellationToken ct = default);
}

public sealed class OnlinePaymentService(
    IRepository<Student> students,
    IRepository<Parent> parents,
    IRepository<StudentParent> links,
    IRepository<PaymobAccount> paymobAccounts,
    IRepository<PaymentIntent> intents,
    IRepository<Lesson> lessons,
    ILessonEntitlements entitlements,
    IPaymentService paymentService,
    IPaymentGateway gateway,
    IPaymentGatewayCredentialProvider credentialProvider,
    ICurrentUser currentUser,
    IClock clock,
    IUnitOfWork unitOfWork,
    IOptions<AppOptions> appOptions) : IOnlinePaymentService
{
    public async Task<PayableContextDto> GetPayableContextAsync(Guid? studentId, CancellationToken ct = default)
    {
        var student = await ResolveAndAuthorizePayerAsync(studentId, ct);
        var status = await paymentService.GetStudentStatusAsync(student.Id, ct);
        var canPay = await IsConfiguredAsync(ct);
        return new PayableContextDto(
            student.Id, student.FullName, student.FullNameAr, status.Balance, "EGP", canPay);
    }

    public async Task<PaymentInitiationDto> CreateCheckoutAsync(CreateCheckoutRequest request, CancellationToken ct = default)
    {
        RequireConsent(request.ConsentAcknowledged);
        var student = await ResolveAndAuthorizePayerAsync(request.StudentId, ct);

        // The whole outstanding balance — never a client-supplied amount (§9 / design D2).
        var status = await paymentService.GetStudentStatusAsync(student.Id, ct);
        var balance = status.Balance;
        if (balance <= 0)
            throw new ConflictException(ValidationMessages.L(
                "There is nothing due to pay right now.", "لا توجد مصاريف مستحقة حاليًا."));

        return await StartCheckoutAsync(student, balance, $"Tuition — {student.FullName}", lessonId: null, ct);
    }

    public async Task<PaymentInitiationDto> CreateLessonCheckoutAsync(CreateLessonCheckoutRequest request, CancellationToken ct = default)
    {
        RequireConsent(request.ConsentAcknowledged);
        var student = await ResolveAndAuthorizePayerAsync(request.StudentId, ct);
        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This account is inactive — contact your center.", "هذا الحساب غير نشط — تواصل مع السنتر."));

        // The lesson's own price for this student (online-only students may pay a different one),
        // read here — never one the payer sent.
        var lesson = await lessons.Query()
            .Where(l => l.Id == request.LessonId && l.IsPublished &&
                l.AccessMode != LessonAccessMode.Groups && l.Price > 0)
            .Select(l => new { l.Title, l.Price, l.OnlinePrice })
            .FirstOrDefaultAsync(ct)
            ?? throw new ConflictException(ValidationMessages.L(
                "This lesson is not for sale.", "هذه الحصة غير معروضة للبيع."));
        if (await entitlements.OwnsAsync(student.Id, request.LessonId, ct))
            throw new ConflictException(ValidationMessages.L(
                "You are already enrolled in this lesson.", "أنت مشترك في هذه الحصة بالفعل."));

        var price = student.IsOnlineOnly && lesson.OnlinePrice is { } online ? online : lesson.Price!.Value;
        return await StartCheckoutAsync(student, price, $"Lesson — {lesson.Title}", request.LessonId, ct);
    }

    /// <summary>Opens the gateway checkout and persists the intent before the payer is redirected;
    /// the stored amount is the only one the webhook will credit.</summary>
    private async Task<PaymentInitiationDto> StartCheckoutAsync(
        Student student, decimal amount, string itemName, Guid? lessonId, CancellationToken ct)
    {
        var account = await ActiveAccountAsync(ct)
            ?? throw new ConflictException(ValidationMessages.L(
                "Online payments are not available for this center yet.",
                "الدفع الإلكتروني غير متاح لهذا السنتر حاليًا."));
        var creds = await credentialProvider.GetForCurrentTenantAsync(account.Environment, ct)
            ?? throw new ConflictException(ValidationMessages.L(
                "Online payments are not available for this center yet.",
                "الدفع الإلكتروني غير متاح لهذا السنتر حاليًا."));

        var reference = Guid.NewGuid().ToString("N");
        var amountCents = (long)decimal.Round(amount * 100, MidpointRounding.AwayFromZero);
        var baseUrl = appOptions.Value.PublicWebUrl.TrimEnd('/');

        var gatewayRequest = new CreatePaymentIntentRequest(
            AmountCents: amountCents,
            CurrencyCode: "EGP",
            SpecialReference: reference,
            ItemName: itemName,
            Billing: new PaymentBillingData(
                student.FirstName, student.LastName,
                Email: "billing@teacheros.app",          // billing metadata only; not the login identity
                PhoneNumber: string.IsNullOrWhiteSpace(student.PhoneNumber) ? "NA" : student.PhoneNumber),
            PaymentMethodIntegrationIds: creds.IntegrationIds,
            NotificationUrl: $"{baseUrl}/api/v1/payments/paymob/webhook",
            RedirectionUrl: $"{baseUrl}/api/v1/payments/paymob/return?reference={reference}",
            Extras: new Dictionary<string, string> { ["studentId"] = student.Id.ToString() });

        var gatewayResult = await gateway.CreatePaymentIntentAsync(gatewayRequest, creds, ct);

        var expiresAt = clock.UtcNow.AddHours(1); // client_secret is one-hour / one-time
        var intent = new PaymentIntent
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            LessonId = lessonId,
            SpecialReference = reference,
            GatewayIntentionId = gatewayResult.GatewayIntentionId,
            GatewayOrderId = gatewayResult.GatewayOrderId,
            Amount = amount,
            IntendedAmountCents = amountCents,
            CurrencyCode = "EGP",
            Provider = PaymentProvider.Paymob,
            Environment = account.Environment,
            Status = PaymentIntentStatus.Pending,
            ClientSecretExpiresAtUtc = expiresAt
        };
        await intents.AddAsync(intent, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new PaymentInitiationDto(
            reference, gatewayResult.CheckoutUrl, amount, "EGP", intent.Status.ToString(), expiresAt);
    }

    public async Task<PaymentStatusDto> GetStatusAsync(string reference, CancellationToken ct = default)
    {
        var intent = await intents.Query().FirstOrDefaultAsync(i => i.SpecialReference == reference, ct)
            ?? throw new NotFoundException(nameof(PaymentIntent), Guid.Empty);
        // Re-authorize on the intent's student so a guessed reference can't read another family's status.
        await ResolveAndAuthorizePayerAsync(intent.StudentId, ct);
        return new PaymentStatusDto(
            intent.SpecialReference, intent.Status.ToString(), intent.Amount, intent.CurrencyCode, intent.PaidAtUtc,
            intent.LessonId);
    }

    public async Task<PayerPaymentsDto> GetPayerPaymentsAsync(Guid? studentId, CancellationToken ct = default)
    {
        var student = await ResolveAndAuthorizePayerAsync(studentId, ct);
        var status = await paymentService.GetStudentStatusAsync(student.Id, ct);
        var transactions = await paymentService.GetTransactionsAsync(1, 100, student.Id, ct);
        var canPay = await IsConfiguredAsync(ct);
        return new PayerPaymentsDto(
            student.Id, student.FullName, student.FullNameAr,
            status.ExpectedTotal, status.PaidTotal, status.Balance, status.Status,
            "EGP", canPay, status.Subscriptions, transactions.Items);
    }

    /// <summary>Egypt PDPL: the payer's name/phone are forwarded to Paymob — require an explicit
    /// privacy-notice acknowledgement before we transmit anything (§9.18).</summary>
    private static void RequireConsent(bool acknowledged)
    {
        if (!acknowledged)
            throw new ConflictException(ValidationMessages.L(
                "Please accept the payment privacy notice to continue.",
                "يرجى الموافقة على إشعار خصوصية الدفع للمتابعة."));
    }

    /// <summary>The single authorization gate for every payer entry point. Returns the student the
    /// caller is allowed to pay for, or throws.</summary>
    private async Task<Student> ResolveAndAuthorizePayerAsync(Guid? studentId, CancellationToken ct)
    {
        // PlatformAdmin bypasses the tenant query filter, so it must never resolve a student here.
        if (currentUser.IsInRole(RoleNames.PlatformAdmin))
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Platform admins cannot make payments on behalf of a center.",
                "لا يمكن لمشرف المنصة تنفيذ المدفوعات نيابة عن السنتر."));

        // Student: pays ONLY for their own profile — the supplied id is ignored entirely.
        if (currentUser.IsInRole(RoleNames.Student))
            return await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
                ?? throw new ForbiddenAccessException(ValidationMessages.L(
                    "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        // Parent: only a child linked to THIS parent (both ends of the StudentParent link checked).
        if (currentUser.IsInRole(RoleNames.Parent))
        {
            if (studentId is not { } childId)
                throw new NotFoundException(nameof(Student), Guid.Empty);
            var parent = await parents.Query().FirstOrDefaultAsync(p => p.UserId == currentUser.UserId, ct)
                ?? throw new ForbiddenAccessException(ValidationMessages.L(
                    "No parent profile is linked to this account.", "لا يوجد ملف ولي أمر مرتبط بهذا الحساب."));
            var linked = await links.Query().AnyAsync(l => l.ParentId == parent.Id && l.StudentId == childId, ct);
            if (!linked)
                throw new ForbiddenAccessException(ValidationMessages.L(
                    "This student is not linked to your account.", "هذا الطالب غير مرتبط بحسابك."));
            return await students.GetByIdAsync(childId, ct)
                ?? throw new NotFoundException(nameof(Student), childId);
        }

        // Teacher / CenterAdmin: any student in their OWN tenant (the global filter blocks the rest).
        if (currentUser.IsInRole(RoleNames.Teacher) || currentUser.IsInRole(RoleNames.CenterAdmin))
        {
            if (studentId is not { } id)
                throw new NotFoundException(nameof(Student), Guid.Empty);
            return await students.GetByIdAsync(id, ct)
                ?? throw new NotFoundException(nameof(Student), id);
        }

        throw new ForbiddenAccessException();
    }

    private async Task<bool> IsConfiguredAsync(CancellationToken ct) =>
        currentUser.TenantId is not null && await ActiveAccountAsync(ct) is not null;

    /// <summary>The tenant's enabled, fully-configured account — Live preferred over Test.</summary>
    private Task<PaymobAccount?> ActiveAccountAsync(CancellationToken ct) =>
        paymobAccounts.Query()
            .Where(a => a.IsEnabled
                && a.SecretKeyEncrypted != null && a.HmacSecretEncrypted != null && a.PublicKey != null)
            .OrderByDescending(a => a.Environment) // Live (2) before Test (1)
            .FirstOrDefaultAsync(ct);
}
