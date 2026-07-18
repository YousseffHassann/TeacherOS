using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Students;

public sealed class CreateStudentRequestValidator : AbstractValidator<CreateStudentRequest>
{
    public CreateStudentRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.FirstNameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastNameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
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
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.FirstNameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastNameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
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
