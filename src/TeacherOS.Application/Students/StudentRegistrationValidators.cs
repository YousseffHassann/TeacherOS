using FluentValidation;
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
    public StudentSignupRequestValidator()
    {
        RuleFor(x => x.FirstName).EnglishName();
        RuleFor(x => x.LastName).EnglishName();
        RuleFor(x => x.FirstNameAr).ArabicName();
        RuleFor(x => x.LastNameAr).ArabicName();
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        // The phone is the teacher's only way to reach a pending signup, so unlike the
        // teacher-facing create form it is required here.
        RuleFor(x => x.PhoneNumber).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(30)
            .Must(p => p!.Select(WhatsAppLink.FoldDigit).Count(char.IsAsciiDigit) >= 8)
            .WithMessage(_ => ValidationMessages.L(
                "Enter a valid phone number.", "أدخل رقم هاتف صحيحًا."));
        RuleFor(x => x.ParentName).MaximumLength(200);
        RuleFor(x => x.ParentName).NotEmpty()
            .When(x => !string.IsNullOrWhiteSpace(x.ParentPhoneNumber) || !string.IsNullOrWhiteSpace(x.ParentEmail))
            .WithMessage(_ => ValidationMessages.L(
                "Enter the parent's name with their contact details.", "أدخل اسم ولي الأمر مع بيانات التواصل الخاصة به."));
        RuleFor(x => x.ParentPhoneNumber).MaximumLength(30);
        RuleFor(x => x.ParentEmail).MaximumLength(256).EmailAddress()
            .When(x => !string.IsNullOrWhiteSpace(x.ParentEmail));
        RuleFor(x => x.ParentRelationship).IsInEnum();
        RuleFor(x => x.Password).StrongPassword();
    }
}
