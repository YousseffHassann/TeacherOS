using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Academics;

public sealed class CreateSubjectRequestValidator : AbstractValidator<CreateSubjectRequest>
{
    public CreateSubjectRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(1000);
    }
}

public sealed class CreateCourseRequestValidator : AbstractValidator<CreateCourseRequest>
{
    public CreateCourseRequestValidator()
    {
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
    }
}

public sealed class UpdateCourseRequestValidator : AbstractValidator<UpdateCourseRequest>
{
    public UpdateCourseRequestValidator()
    {
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.GradeLevel).MaximumLength(50);
    }
}

public sealed class CreateGroupRequestValidator : AbstractValidator<CreateGroupRequest>
{
    public CreateGroupRequestValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Capacity).GreaterThan(0).When(x => x.Capacity is not null);
        RuleFor(x => x.ScheduleSummary).MaximumLength(300);
    }
}

public sealed class UpdateGroupRequestValidator : AbstractValidator<UpdateGroupRequest>
{
    public UpdateGroupRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Capacity).GreaterThan(0).When(x => x.Capacity is not null);
        RuleFor(x => x.ScheduleSummary).MaximumLength(300);
    }
}

public sealed class EnrollStudentsRequestValidator : AbstractValidator<EnrollStudentsRequest>
{
    public EnrollStudentsRequestValidator()
    {
        RuleFor(x => x.StudentIds).NotEmpty().WithMessage(_ => ValidationMessages.L(
            "Select at least one student.",
            "اختر طالبًا واحدًا على الأقل."));
    }
}
