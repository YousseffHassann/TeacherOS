using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Billing;

/// <summary>Where a tenant stands with the platform subscription right now.</summary>
public sealed record SubscriptionStateDto(
    string State,               // Active | Grace | Expired
    DateTime? PaidUntilUtc,
    DateTime? GraceEndsUtc,
    int DaysRemaining);         // whole days until PaidUntilUtc (0 once past it)

public sealed record PlatformPaymentDto(
    Guid Id,
    string Method,              // Manual | Paymob
    string Status,              // Pending | Paid | Failed
    decimal Amount,
    string CurrencyCode,
    int Months,
    string? Note,
    DateTime CreatedAtUtc,
    DateTime? PaidAtUtc,
    DateTime? PaidUntilUtc);

/// <summary>The center-facing billing screen: state + price + how to pay + history.</summary>
public sealed record TenantSubscriptionDto(
    SubscriptionStateDto Subscription,
    decimal MonthlyPrice,
    string CurrencyCode,
    bool CanPayOnline,
    IReadOnlyList<PlatformPaymentDto> Payments);

public sealed record PlatformCheckoutDto(
    string Reference,
    string CheckoutUrl,
    decimal Amount,
    string CurrencyCode);

/// <summary>Platform admin records money received outside the app. Amount defaults to
/// months × the tenant's monthly price when omitted.</summary>
public sealed record RecordPlatformPaymentRequest(int Months, decimal? Amount, string? Note);

public sealed record SetTenantPriceRequest(decimal? MonthlyPriceEgp);

public sealed class RecordPlatformPaymentRequestValidator : AbstractValidator<RecordPlatformPaymentRequest>
{
    public RecordPlatformPaymentRequestValidator()
    {
        RuleFor(x => x.Months).InclusiveBetween(1, 24).WithMessage(_ => ValidationMessages.L(
            "Months must be between 1 and 24.", "عدد الشهور يجب أن يكون بين 1 و24."));
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).When(x => x.Amount is not null)
            .WithMessage(_ => ValidationMessages.L(
                "Amount cannot be negative.", "المبلغ لا يمكن أن يكون سالبًا."));
        RuleFor(x => x.Note).MaximumLength(500);
    }
}

public sealed class SetTenantPriceRequestValidator : AbstractValidator<SetTenantPriceRequest>
{
    public SetTenantPriceRequestValidator()
    {
        RuleFor(x => x.MonthlyPriceEgp).InclusiveBetween(0, 1_000_000).When(x => x.MonthlyPriceEgp is not null)
            .WithMessage(_ => ValidationMessages.L(
                "The monthly price is out of range.", "السعر الشهري خارج النطاق المسموح."));
    }
}
