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
public sealed record CreateCheckoutRequest(
    Guid? StudentId,
    bool ConsentAcknowledged,
    // Null = the center's first option, so older clients keep working.
    OnlinePaymentChannel? Channel = null,
    // Required for a kiosk code only: the gateway issues the code against a mobile number.
    string? MobileNumber = null);

/// <summary>Enroll in one lesson sold on its own. Again no amount: the lesson's own price is charged.</summary>
public sealed record CreateLessonCheckoutRequest(
    Guid LessonId,
    Guid? StudentId,
    bool ConsentAcknowledged,
    OnlinePaymentChannel? Channel = null,
    string? MobileNumber = null);

/// <summary>An unpaid kiosk code the payer already holds for the same thing.</summary>
public sealed record OpenKioskPaymentDto(
    string Reference, string Code, decimal Amount, string CurrencyCode, DateTime ExpiresAtUtc);

/// <summary>The ways to pay on offer, plus any kiosk code still waiting to be paid — shown so a
/// family doesn't pay by card and then pay the code too.</summary>
public sealed record PayerPaymentOptionsDto(
    IReadOnlyList<PaymentOptionDto> Options, OpenKioskPaymentDto? OpenKioskPayment);

public sealed record PaymentInitiationDto(
    string Reference,
    // Null for a kiosk code: there is nowhere to redirect to, the status page shows the code.
    string? CheckoutUrl,
    decimal Amount,
    string CurrencyCode,
    string Status,
    DateTime? ExpiresAtUtc);

public sealed record PaymentStatusDto(
    string Reference,
    string Status,
    decimal Amount,
    string CurrencyCode,
    DateTime? PaidAtUtc,
    // Set when the payment enrolls the student in one lesson, so the return page can open it.
    Guid? LessonId = null,
    string? KioskCode = null,
    DateTime? KioskCodeExpiresAtUtc = null);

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
    /// <summary>The ways to pay for tuition, or for one lesson when <paramref name="lessonId"/> is given.</summary>
    Task<PayerPaymentOptionsDto> GetPaymentOptionsAsync(Guid? studentId, Guid? lessonId, CancellationToken ct = default);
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
    IRepository<PaymentIntent> intents,
    IRepository<Lesson> lessons,
    ILessonEntitlements entitlements,
    IPaymentService paymentService,
    IOnlinePaymentOptions paymentOptions,
    IPaymentGateway paymob,
    IKashierGateway kashier,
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
        var canPay = await paymentOptions.IsConfiguredAsync(ct);
        return new PayableContextDto(
            student.Id, student.FullName, student.FullNameAr, status.Balance, "EGP", canPay);
    }

    public async Task<PayerPaymentOptionsDto> GetPaymentOptionsAsync(
        Guid? studentId, Guid? lessonId, CancellationToken ct = default)
    {
        var student = await ResolveAndAuthorizePayerAsync(studentId, ct);
        var available = await paymentOptions.GetAsync(ct);
        var open = await OpenKioskIntents(student.Id, lessonId, available.Environment, clock.UtcNow)
            .FirstOrDefaultAsync(ct);
        return new PayerPaymentOptionsDto(
            available.Options,
            open is null ? null : new OpenKioskPaymentDto(
                open.SpecialReference, open.KioskCode!, open.Amount, open.CurrencyCode, open.KioskCodeExpiresAtUtc!.Value));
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

        return await StartCheckoutAsync(
            student, balance, $"Tuition — {student.FullName}", lessonId: null, request.Channel, request.MobileNumber, ct);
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
        return await StartCheckoutAsync(
            student, price, $"Lesson — {lesson.Title}", request.LessonId, request.Channel, request.MobileNumber, ct);
    }

    /// <summary>Opens the checkout on the chosen channel and persists the intent before the payer
    /// leaves; the stored amount is the only one the webhook will credit.</summary>
    private async Task<PaymentInitiationDto> StartCheckoutAsync(
        Student student, decimal amount, string itemName, Guid? lessonId,
        OnlinePaymentChannel? channel, string? mobileNumber, CancellationToken ct)
    {
        var available = await paymentOptions.GetAsync(ct);
        if (available.Options.Count == 0) throw NotAvailable();
        var option = channel is { } wanted
            ? available.Find(wanted) ?? throw new ConflictException(ValidationMessages.L(
                "This payment method is not available at your center.", "وسيلة الدفع هذه غير متاحة في سنترك."))
            : available.Options[0];

        var provider = option.Channel == OnlinePaymentChannel.Paymob ? PaymentProvider.Paymob : PaymentProvider.Kashier;
        var creds = await credentialProvider.GetForCurrentTenantAsync(provider, available.Environment, ct)
            ?? throw NotAvailable();

        var intent = new PaymentIntent
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            LessonId = lessonId,
            SpecialReference = Guid.NewGuid().ToString("N"),
            Amount = amount,
            IntendedAmountCents = (long)decimal.Round(amount * 100, MidpointRounding.AwayFromZero),
            CurrencyCode = "EGP",
            Provider = provider,
            Environment = available.Environment,
            Status = PaymentIntentStatus.Pending
        };

        return option.Channel == OnlinePaymentChannel.Kiosk
            ? await StartKioskAsync(intent, mobileNumber, creds, ct)
            : await StartHostedAsync(intent, student, itemName, option, creds, ct);
    }

    /// <summary>Card, wallet and the other methods paid on the gateway's own page.</summary>
    private async Task<PaymentInitiationDto> StartHostedAsync(
        PaymentIntent intent, Student student, string itemName, PaymentOptionDto option,
        PaymentGatewayCredentials creds, CancellationToken ct)
    {
        var isKashier = intent.Provider == PaymentProvider.Kashier;
        var expiresAt = clock.UtcNow.AddHours(1); // Paymob's client_secret is one-hour / one-time
        var request = new CreatePaymentIntentRequest(
            AmountCents: intent.IntendedAmountCents,
            CurrencyCode: intent.CurrencyCode,
            SpecialReference: intent.SpecialReference,
            ItemName: itemName,
            Billing: new PaymentBillingData(
                student.FirstName, student.LastName,
                Email: "billing@teacheros.app",          // billing metadata only; not the login identity
                PhoneNumber: string.IsNullOrWhiteSpace(student.PhoneNumber) ? "NA" : student.PhoneNumber),
            PaymentMethodIntegrationIds: creds.IntegrationIds,
            NotificationUrl: NotificationUrl(intent.Provider),
            RedirectionUrl: ReturnUrl(intent),
            Extras: new Dictionary<string, string> { ["studentId"] = student.Id.ToString() },
            AllowedMethods: option.Methods,
            ExpiresAtUtc: expiresAt);

        IPaymentGateway gateway = isKashier ? kashier : paymob;
        var result = await gateway.CreatePaymentIntentAsync(request, creds, ct);

        intent.GatewayIntentionId = result.GatewayIntentionId;
        intent.GatewayOrderId = result.GatewayOrderId;
        intent.ClientSecretExpiresAtUtc = expiresAt;
        await intents.AddAsync(intent, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new PaymentInitiationDto(
            intent.SpecialReference, result.CheckoutUrl, intent.Amount, intent.CurrencyCode,
            intent.Status.ToString(), expiresAt);
    }

    /// <summary>A cash reference code. Codes can't be cancelled, so one that is still payable for
    /// the same thing at the same price is handed back instead of issuing a second payable code.</summary>
    private async Task<PaymentInitiationDto> StartKioskAsync(
        PaymentIntent intent, string? mobileNumber, PaymentGatewayCredentials creds, CancellationToken ct)
    {
        var existing = await OpenKioskIntents(
                intent.StudentId, intent.LessonId, intent.Environment, clock.UtcNow.Add(MinimumKioskTimeLeft))
            .FirstOrDefaultAsync(i => i.IntendedAmountCents == intent.IntendedAmountCents, ct);
        if (existing is not null) return KioskInitiation(existing);

        var result = await kashier.CreateKioskCodeAsync(
            new CreateKioskCodeRequest(
                intent.IntendedAmountCents, intent.CurrencyCode, intent.SpecialReference,
                EgyptianMobile(mobileNumber), NotificationUrl(intent.Provider), ReturnUrl(intent)),
            creds, ct);

        intent.Method = OnlinePaymentMethod.Kiosk;
        intent.KioskCode = result.Code;
        intent.KioskCodeExpiresAtUtc = result.ExpiresAtUtc;
        intent.GatewayIntentionId = result.GatewayOrderId;
        await intents.AddAsync(intent, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return KioskInitiation(intent);
    }

    /// <summary>Too little time left to reach an outlet: issue a fresh code instead.</summary>
    private static readonly TimeSpan MinimumKioskTimeLeft = TimeSpan.FromMinutes(15);

    /// <summary>Unpaid kiosk codes for the same student and the same purchase, newest first.</summary>
    private IQueryable<PaymentIntent> OpenKioskIntents(
        Guid studentId, Guid? lessonId, PaymentEnvironment environment, DateTime payableAfterUtc) =>
        intents.Query()
            .Where(i => i.StudentId == studentId && i.LessonId == lessonId
                && i.Environment == environment
                && i.Status == PaymentIntentStatus.Pending
                && i.KioskCode != null && i.KioskCodeExpiresAtUtc > payableAfterUtc)
            .OrderByDescending(i => i.CreatedAtUtc);

    private static PaymentInitiationDto KioskInitiation(PaymentIntent intent) => new(
        intent.SpecialReference, CheckoutUrl: null, intent.Amount, intent.CurrencyCode,
        intent.Status.ToString(), intent.KioskCodeExpiresAtUtc);

    /// <summary>The national form (01XXXXXXXXX) the kiosk network expects.</summary>
    private static string EgyptianMobile(string? mobileNumber)
    {
        var digits = RegistrationPhoneNumber.TryNormalize(mobileNumber, "20");
        return digits is not null && digits.StartsWith("20", StringComparison.Ordinal)
            ? "0" + digits[2..]
            : throw new ConflictException(ValidationMessages.L(
                "Enter a valid Egyptian mobile number to get a kiosk code.",
                "أدخل رقم موبايل مصري صحيح للحصول على كود الدفع."));
    }

    private string NotificationUrl(PaymentProvider provider) =>
        $"{PublicBaseUrl}/api/v1/payments/{ProviderSegment(provider)}/webhook";

    /// <summary>Kashier appends its own query string to the redirect URL, so our reference
    /// travels in the path there.</summary>
    private string ReturnUrl(PaymentIntent intent) => intent.Provider == PaymentProvider.Kashier
        ? $"{PublicBaseUrl}/api/v1/payments/kashier/return/{intent.SpecialReference}"
        : $"{PublicBaseUrl}/api/v1/payments/paymob/return?reference={intent.SpecialReference}";

    private static string ProviderSegment(PaymentProvider provider) =>
        provider == PaymentProvider.Kashier ? "kashier" : "paymob";

    private string PublicBaseUrl => appOptions.Value.PublicWebUrl.TrimEnd('/');

    private static ConflictException NotAvailable() => new(ValidationMessages.L(
        "Online payments are not available for this center yet.",
        "الدفع الإلكتروني غير متاح لهذا السنتر حاليًا."));

    public async Task<PaymentStatusDto> GetStatusAsync(string reference, CancellationToken ct = default)
    {
        var intent = await intents.Query().FirstOrDefaultAsync(i => i.SpecialReference == reference, ct)
            ?? throw new NotFoundException(nameof(PaymentIntent), Guid.Empty);
        // Re-authorize on the intent's student so a guessed reference can't read another family's status.
        // A student always resolves to THEMSELVES whatever id is passed, so the result must be compared.
        var student = await ResolveAndAuthorizePayerAsync(intent.StudentId, ct);
        if (student.Id != intent.StudentId)
            throw new NotFoundException(nameof(PaymentIntent), Guid.Empty);
        return new PaymentStatusDto(
            intent.SpecialReference, intent.Status.ToString(), intent.Amount, intent.CurrencyCode, intent.PaidAtUtc,
            intent.LessonId, intent.KioskCode, intent.KioskCodeExpiresAtUtc);
    }

    public async Task<PayerPaymentsDto> GetPayerPaymentsAsync(Guid? studentId, CancellationToken ct = default)
    {
        var student = await ResolveAndAuthorizePayerAsync(studentId, ct);
        var status = await paymentService.GetStudentStatusAsync(student.Id, ct);
        var transactions = await paymentService.GetTransactionsAsync(1, 100, student.Id, ct);
        var canPay = await paymentOptions.IsConfiguredAsync(ct);
        return new PayerPaymentsDto(
            student.Id, student.FullName, student.FullNameAr,
            status.ExpectedTotal, status.PaidTotal, status.Balance, status.Status,
            "EGP", canPay, status.Subscriptions, transactions.Items);
    }

    /// <summary>Egypt PDPL: the payer's name/phone are forwarded to the gateway — require an explicit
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
}
