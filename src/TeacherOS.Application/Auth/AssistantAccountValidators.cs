using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Auth;

public sealed class CreateAssistantAccountRequestValidator : AbstractValidator<CreateAssistantAccountRequest>
{
    public CreateAssistantAccountRequestValidator()
    {
        AssistantNameRules.Apply(this,
            x => x.FirstName, x => x.LastName, x => x.FirstNameAr, x => x.LastNameAr, x => x.PhoneNumber);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).StrongPassword();
    }
}

public sealed class UpdateAssistantAccountRequestValidator : AbstractValidator<UpdateAssistantAccountRequest>
{
    public UpdateAssistantAccountRequestValidator()
    {
        AssistantNameRules.Apply(this,
            x => x.FirstName, x => x.LastName, x => x.FirstNameAr, x => x.LastNameAr, x => x.PhoneNumber);
    }
}

public sealed class ResetAssistantPasswordRequestValidator : AbstractValidator<ResetAssistantPasswordRequest>
{
    public ResetAssistantPasswordRequestValidator()
    {
        RuleFor(x => x.NewPassword).StrongPassword();
    }
}

/// <summary>Bilingual name rules shared by create and update — the same shape the owner's
/// own registration enforces, so assistants display correctly in both UI languages.</summary>
internal static class AssistantNameRules
{
    public static void Apply<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, string>> firstName,
        System.Linq.Expressions.Expression<Func<T, string>> lastName,
        System.Linq.Expressions.Expression<Func<T, string>> firstNameAr,
        System.Linq.Expressions.Expression<Func<T, string>> lastNameAr,
        System.Linq.Expressions.Expression<Func<T, string?>> phoneNumber)
    {
        validator.RuleFor(firstName).NotEmpty().MaximumLength(100);
        validator.RuleFor(lastName).NotEmpty().MaximumLength(100);
        validator.RuleFor(firstNameAr).NotEmpty().MaximumLength(100)
            .Matches(@"[؀-ۿ]").WithMessage(_ => ValidationMessages.L(
                "The Arabic first name must be written in Arabic.",
                "يجب كتابة الاسم الأول بالعربية بأحرف عربية."));
        validator.RuleFor(lastNameAr).NotEmpty().MaximumLength(100)
            .Matches(@"[؀-ۿ]").WithMessage(_ => ValidationMessages.L(
                "The Arabic last name must be written in Arabic.",
                "يجب كتابة اسم العائلة بالعربية بأحرف عربية."));
        validator.RuleFor(phoneNumber).MaximumLength(30);
    }
}
