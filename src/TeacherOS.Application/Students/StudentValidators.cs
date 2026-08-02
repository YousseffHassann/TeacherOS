using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Students;

/// <summary>Script constraints for the bilingual name fields, shared by create + update.</summary>
internal static class StudentNameRules
{
    // Latin letters only (plus space / hyphen / apostrophe for compound names like "Abdel-Rahman").
    internal const string EnglishNamePattern = @"^[A-Za-z][A-Za-z '\-]*$";
    // Arabic letters + marks + tatweel only (plus space / hyphen / apostrophe).
    internal const string ArabicNamePattern = @"^[ء-ي][ء-يً-ْـ '\-]*$";

    internal static IRuleBuilderOptions<T, string> EnglishName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(100)
            .Matches(EnglishNamePattern).WithMessage(_ => ValidationMessages.L(
                "Use English letters only for the English name.",
                "استخدم حروفًا إنجليزية فقط للاسم بالإنجليزية."));

    internal static IRuleBuilderOptions<T, string> ArabicName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(100)
            .Matches(ArabicNamePattern).WithMessage(_ => ValidationMessages.L(
                "Use Arabic letters only for the Arabic name.",
                "استخدم حروفًا عربية فقط للاسم بالعربية."));
}

public sealed class CreateStudentRequestValidator : AbstractValidator<CreateStudentRequest>
{
    public CreateStudentRequestValidator()
    {
        RuleFor(x => x.FirstName).EnglishName();
        RuleFor(x => x.LastName).EnglishName();
        RuleFor(x => x.FirstNameAr).ArabicName();
        RuleFor(x => x.LastNameAr).ArabicName();
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        RuleFor(x => x.Gender).MaximumLength(20);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.ExternalCode).MaximumLength(50);
        RuleForEach(x => x.Parents).SetValidator(new CreateStudentParentLinkValidator());
    }
}

public sealed class UpdateStudentRequestValidator : AbstractValidator<UpdateStudentRequest>
{
    public UpdateStudentRequestValidator()
    {
        RuleFor(x => x.FirstName).EnglishName();
        RuleFor(x => x.LastName).EnglishName();
        RuleFor(x => x.FirstNameAr).ArabicName();
        RuleFor(x => x.LastNameAr).ArabicName();
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        RuleFor(x => x.Gender).MaximumLength(20);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.ExternalCode).MaximumLength(50);
    }
}

/// <summary>Each attached parent is either an existing one (ParentId) or a new one described
/// inline (needs at least a first + last name). Exactly one of the two forms must be present.</summary>
public sealed class CreateStudentParentLinkValidator : AbstractValidator<CreateStudentParentLink>
{
    public CreateStudentParentLinkValidator()
    {
        RuleFor(x => x)
            .Must(x => x.ParentId is not null
                || (!string.IsNullOrWhiteSpace(x.FirstName) && !string.IsNullOrWhiteSpace(x.LastName)))
            .WithMessage(_ => ValidationMessages.L(
                "Choose an existing parent or enter a new parent's first and last name.",
                "اختر ولي أمر موجودًا أو أدخل الاسم الأول والأخير لولي أمر جديد."));
        RuleFor(x => x.FirstName).MaximumLength(100);
        RuleFor(x => x.LastName).MaximumLength(100);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}
