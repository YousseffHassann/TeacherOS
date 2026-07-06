using FluentValidation;

namespace TeacherOS.Application.Students;

public sealed class CreateStudentRequestValidator : AbstractValidator<CreateStudentRequest>
{
    public CreateStudentRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.ExternalCode).MaximumLength(50);
    }
}

public sealed class UpdateStudentRequestValidator : AbstractValidator<UpdateStudentRequest>
{
    public UpdateStudentRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.ExternalCode).MaximumLength(50);
    }
}
