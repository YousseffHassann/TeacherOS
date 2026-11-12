using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Billing;

/// <summary>Cached "when does this tenant's subscription end" lookup for the per-request
/// enforcement gate, invalidated whenever a payment or price change moves the date.</summary>
public interface ISubscriptionStatusCache
{
    Task<DateTime?> GetSubscribedUntilAsync(Guid tenantId, CancellationToken ct = default);
    void Invalidate(Guid tenantId);
}

/// <summary>Processes Paymob callbacks for PLATFORM subscription payments (the platform's own
/// merchant account), mirroring the tenant-payment webhook's trust model.</summary>
public interface IPlatformBillingWebhookService
{
    Task<WebhookProcessResult> ProcessCallbackAsync(string rawBody, string? receivedHmac, CancellationToken ct = default);
}

public interface IPlatformBillingService
{
    /// <summary>The caller's own center: subscription state, price, and payment history.</summary>
    Task<TenantSubscriptionDto> GetMySubscriptionAsync(CancellationToken ct = default);

    /// <summary>Starts a Paymob hosted checkout for ONE month of the caller's center fee.</summary>
    Task<PlatformCheckoutDto> CreateCheckoutAsync(CancellationToken ct = default);

    /// <summary>Platform admin: record a manual payment (InstaPay/wallet/bank) and extend the
    /// subscription by the paid months.</summary>
    Task<TenantSubscriptionDto> RecordManualPaymentAsync(
        Guid tenantId, RecordPlatformPaymentRequest request, CancellationToken ct = default);

    /// <summary>Platform admin: set (or clear, back to the default) a center's per-student price.</summary>
    Task SetPriceAsync(Guid tenantId, SetTenantPriceRequest request, CancellationToken ct = default);
}

public sealed class PlatformBillingService(
    IRepository<Tenant> tenants,
    IRepository<PlatformPayment> payments,
    IRepository<Student> students,
    IPaymentGateway gateway,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    ISubscriptionStatusCache statusCache,
    IOptions<PlatformBillingOptions> options,
    IOptions<AppOptions> appOptions,
    IValidator<RecordPlatformPaymentRequest> recordValidator,
    IValidator<SetTenantPriceRequest> priceValidator,
    ILogger<PlatformBillingService> logger) : IPlatformBillingService
{
    public async Task<TenantSubscriptionDto> GetMySubscriptionAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        return await BuildSubscriptionDtoAsync(tenant, ct);
    }

    public async Task<PlatformCheckoutDto> CreateCheckoutAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);

        var creds = BuildPlatformCredentials(options.Value)
            ?? throw new ConflictException(ValidationMessages.L(
                "Online payment is not available right now — contact Muthabr to renew.",
                "الدفع الإلكتروني غير متاح حاليًا — تواصل مع مثابر للتجديد."));

        var fee = await ComputeFeeAsync(tenant, ct);
        var price = fee.MonthlyPrice;
        if (fee.BillableStudents == 0)
            throw new ConflictException(ValidationMessages.L(
                "This center has no active students yet, so there is nothing to pay.",
                "لا يوجد طلاب نشطون في هذا السنتر بعد، لذلك لا يوجد مبلغ مستحق."));
        if (price <= 0)
            throw new ConflictException(ValidationMessages.L(
                "No subscription price is set for this center — contact Muthabr.",
                "لا يوجد سعر اشتراك محدد لهذا السنتر — تواصل مع مثابر."));

        var reference = Guid.NewGuid().ToString("N");
        var amountCents = (long)decimal.Round(price * 100, MidpointRounding.AwayFromZero);
        var baseUrl = appOptions.Value.PublicWebUrl.TrimEnd('/');

        var gatewayResult = await gateway.CreatePaymentIntentAsync(new CreatePaymentIntentRequest(
            AmountCents: amountCents,
            CurrencyCode: "EGP",
            SpecialReference: reference,
            ItemName: $"Muthabr monthly subscription — {tenant.Name}",
            Billing: new PaymentBillingData(
                "Muthabr", tenant.Name,
                Email: "billing@teacheros.app",  // billing metadata only; not a login identity
                PhoneNumber: "NA"),
            PaymentMethodIntegrationIds: creds.IntegrationIds,
            NotificationUrl: $"{baseUrl}/api/v1/billing/paymob/webhook",
            RedirectionUrl: $"{baseUrl}/api/v1/billing/paymob/return?reference={reference}",
            Extras: new Dictionary<string, string> { ["tenantId"] = tenant.Id.ToString() }),
            creds, ct);

        await payments.AddAsync(new PlatformPayment
        {
            TenantId = tenant.Id,
            Method = PlatformPaymentMethod.Paymob,
            Status = PlatformPaymentStatus.Pending,
            Amount = price,
            AmountCents = amountCents,
            Months = 1,
            StudentCount = fee.BillableStudents,
            PricePerStudent = fee.PricePerStudent,
            SpecialReference = reference,
            GatewayIntentionId = gatewayResult.GatewayIntentionId,
            GatewayOrderId = gatewayResult.GatewayOrderId,
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new PlatformCheckoutDto(reference, gatewayResult.CheckoutUrl, price, "EGP");
    }

    public async Task<TenantSubscriptionDto> RecordManualPaymentAsync(
        Guid tenantId, RecordPlatformPaymentRequest request, CancellationToken ct = default)
    {
        await recordValidator.ValidateAndThrowAsync(request, ct);

        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);

        var fee = await ComputeFeeAsync(tenant, ct);
        var amount = request.Amount ?? fee.MonthlyPrice * request.Months;
        var paidUntil = ExtendSubscription(tenant, request.Months);
        await payments.AddAsync(new PlatformPayment
        {
            TenantId = tenant.Id,
            Method = PlatformPaymentMethod.Manual,
            Status = PlatformPaymentStatus.Paid,
            Amount = amount,
            AmountCents = (long)decimal.Round(amount * 100, MidpointRounding.AwayFromZero),
            Months = request.Months,
            StudentCount = fee.BillableStudents,
            PricePerStudent = fee.PricePerStudent,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            RecordedByUserId = currentUser.UserId,
            PaidAtUtc = clock.UtcNow,
            PaidUntilUtc = paidUntil,
        }, ct);

        await unitOfWork.SaveChangesAsync(ct);
        statusCache.Invalidate(tenant.Id);
        logger.LogInformation("Manual platform payment recorded for tenant {TenantId}: {Months} month(s), paid until {PaidUntil}",
            tenant.Id, request.Months, paidUntil);

        return await BuildSubscriptionDtoAsync(tenant, ct);
    }

    public async Task SetPriceAsync(Guid tenantId, SetTenantPriceRequest request, CancellationToken ct = default)
    {
        await priceValidator.ValidateAndThrowAsync(request, ct);

        var tenant = await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);

        tenant.PricePerStudentEgp = request.PricePerStudentEgp;
        await unitOfWork.SaveChangesAsync(ct);
        statusCache.Invalidate(tenant.Id);
    }

    /* --------------------------------------------------------------- shared */

    /// <summary>Months are appended to whatever is still paid; an expired subscription restarts
    /// from now (paying one month after two lapsed weeks must not eat the lapsed time).</summary>
    public static DateTime Extend(DateTime? subscribedUntil, DateTime now, int months)
    {
        var from = subscribedUntil is { } current && current > now ? current : now;
        return from.AddMonths(months);
    }

    private DateTime ExtendSubscription(Tenant tenant, int months)
    {
        var paidUntil = Extend(tenant.SubscribedUntilUtc, clock.UtcNow, months);
        tenant.SubscribedUntilUtc = paidUntil;
        return paidUntil;
    }

    /// <summary>The single source of truth for Active/Grace/Expired, shared by the enforcement
    /// middleware, the billing screens, and the admin list.</summary>
    public static SubscriptionStateDto ComputeState(DateTime? subscribedUntil, DateTime now, int graceDays)
    {
        if (subscribedUntil is not { } until)
            return new SubscriptionStateDto("Expired", null, null, 0);

        var graceEnds = until.AddDays(graceDays);
        var daysRemaining = Math.Max(0, (int)Math.Ceiling((until - now).TotalDays));

        var state = now < until ? "Active" : now < graceEnds ? "Grace" : "Expired";
        return new SubscriptionStateDto(state, until, graceEnds, daysRemaining);
    }

    /// <summary>The platform's own merchant credentials from configuration, or null when online
    /// checkout is off or incompletely configured.</summary>
    public static PaymentGatewayCredentials? BuildPlatformCredentials(PlatformBillingOptions options)
    {
        if (!options.PaymobEnabled
            || string.IsNullOrWhiteSpace(options.PaymobSecretKey)
            || string.IsNullOrWhiteSpace(options.PaymobPublicKey)
            || string.IsNullOrWhiteSpace(options.PaymobHmacSecret)
            || options.PaymobIntegrationIds.Length == 0)
            return null;

        var environment = string.Equals(options.PaymobEnvironment, "Live", StringComparison.OrdinalIgnoreCase)
            ? PaymentEnvironment.Live
            : PaymentEnvironment.Test;

        return new PaymentGatewayCredentials(
            PaymentProvider.Paymob, environment,
            options.PaymobSecretKey, options.PaymobPublicKey, options.PaymobHmacSecret,
            PreviousHmacSecret: null, PreviousHmacValidUntilUtc: null,
            options.PaymobIntegrationIds, ApiKey: null);
    }

    /// <summary>The students a center pays for: on the roster now (active, approved by the
    /// teacher, not deleted). Pending self-signups and archived students are free.</summary>
    public static IQueryable<Student> BillableStudents(IQueryable<Student> students) =>
        students.IgnoreQueryFilters()
            .Where(s => !s.IsDeleted && s.IsActive && s.RegistrationStatus == StudentRegistrationStatus.Approved);

    public static decimal ResolvePricePerStudent(Tenant tenant, PlatformBillingOptions options) =>
        tenant.PricePerStudentEgp ?? options.DefaultPricePerStudentEgp;

    private sealed record Fee(int BillableStudents, decimal PricePerStudent)
    {
        public decimal MonthlyPrice => BillableStudents * PricePerStudent;
    }

    private async Task<Fee> ComputeFeeAsync(Tenant tenant, CancellationToken ct)
    {
        var count = await BillableStudents(students.Query()).CountAsync(s => s.TenantId == tenant.Id, ct);
        return new Fee(count, ResolvePricePerStudent(tenant, options.Value));
    }

    private async Task<TenantSubscriptionDto> BuildSubscriptionDtoAsync(Tenant tenant, CancellationToken ct)
    {
        var history = await payments.Query()
            .Where(p => p.TenantId == tenant.Id)
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(50)
            .Select(p => new PlatformPaymentDto(
                p.Id, p.Method.ToString(), p.Status.ToString(), p.Amount, p.CurrencyCode,
                p.Months, p.Note, p.CreatedAtUtc, p.PaidAtUtc, p.PaidUntilUtc,
                p.StudentCount, p.PricePerStudent))
            .ToListAsync(ct);

        var fee = await ComputeFeeAsync(tenant, ct);
        return new TenantSubscriptionDto(
            ComputeState(tenant.SubscribedUntilUtc, clock.UtcNow, options.Value.GraceDays),
            fee.MonthlyPrice,
            "EGP",
            BuildPlatformCredentials(options.Value) is not null,
            history,
            fee.PricePerStudent,
            fee.BillableStudents);
    }

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
    }
}
