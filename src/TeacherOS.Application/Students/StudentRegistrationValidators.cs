using FluentValidation;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Auth;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Students;

public sealed class CreateRegistrationLinkRequestValidator : AbstractValidator<CreateRegistrationLinkRequest>
{
    public CreateRegistrationLinkRequestValidator()
    {
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        RuleFor(x => x.MaxUses).InclusiveBetween(1, 10_000).When(x => x.MaxUses is not null);
        // An online-only student sees lessons only through a group and can unlock them only
        // by paying a plan, so an online-only link must preset both — otherwise every signup
        // would land approved-but-stuck: nothing to watch and nothing to pay.
        RuleFor(x => x.GroupId).NotNull().When(x => x.IsOnlineOnly)
            .WithMessage(_ => ValidationMessages.L(
                "Online-only links must enroll students into a group — it is how they receive lessons.",
                "روابط الطلاب الأونلاين يجب أن تضم الطلاب إلى مجموعة — فهي طريقة وصول الدروس إليهم."));
        RuleFor(x => x.PaymentPlanId).NotNull().When(x => x.IsOnlineOnly)
            .WithMessage(_ => ValidationMessages.L(
                "Online-only links must set a payment plan — students unlock lessons by paying it from the portal.",
                "روابط الطلاب الأونلاين يجب أن تحدد خطة دفع — يفتح الطلاب الدروس بسدادها من البوابة."));
    }
}

public sealed class StudentSignupRequestValidator : AbstractValidator<StudentSignupRequest>
{
    public StudentSignupRequestValidator(IOptions<AppOptions>? options = null)
    {
        RuleFor(x => x.FirstName).EnglishName();
        RuleFor(x => x.LastName).EnglishName();
        RuleFor(x => x.FirstNameAr).ArabicName();
        RuleFor(x => x.LastNameAr).ArabicName();
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        // The phone is the teacher's only way to reach a pending signup, so unlike the
        // teacher-facing create form it is required here. WithMessage binds to the one rule
        // before it, so each step repeats it — otherwise an empty field falls back to
        // FluentValidation's half-English default text.
        var countryCode = options?.Value.DefaultPhoneCountryCode ?? "20";
        RuleFor(x => x.PhoneNumber).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(_ => InvalidPhone)
            .MaximumLength(30).WithMessage(_ => InvalidPhone)
            .Must(p => RegistrationPhoneNumber.TryNormalize(p, countryCode) is not null).WithMessage(_ => InvalidPhone);
        RuleFor(x => x.ParentName).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(_ => ParentNameRequired)
            .MaximumLength(100).WithMessage(_ => ParentNameRequired);
        RuleFor(x => x.ParentPhoneNumber).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(_ => InvalidParentPhone)
            .MaximumLength(30).WithMessage(_ => InvalidParentPhone)
            .Must(p => RegistrationPhoneNumber.TryNormalize(p, countryCode) is not null).WithMessage(_ => InvalidParentPhone);
        RuleFor(x => x.ParentRelationship).IsInEnum();
        RuleFor(x => x.Password).StrongPassword();
    }

    private static string InvalidPhone => ValidationMessages.L(
        "Enter a valid mobile number.", "أدخل رقم هاتف محمول صحيحًا.");

    private static string ParentNameRequired => ValidationMessages.L(
        "Enter the parent's name (up to 100 characters).", "أدخل اسم ولي الأمر (حتى ١٠٠ حرف).");

    private static string InvalidParentPhone => ValidationMessages.L(
        "Enter a valid parent mobile number.", "أدخل رقم هاتف محمول صحيحًا لولي الأمر.");
}
