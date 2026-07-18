using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Students;

public sealed record CreatePortalAccountRequest(string Email, string Password);

public sealed record PortalAccountDto(Guid StudentId, string Email, bool HasAccount);

public interface IStudentPortalService
{
    /// <summary>Creates a login (Student role) for an existing student profile.</summary>
    Task<PortalAccountDto> CreateAccountAsync(Guid studentId, CreatePortalAccountRequest request, CancellationToken ct = default);
    Task<PortalAccountDto> GetAccountStatusAsync(Guid studentId, CancellationToken ct = default);
}

public sealed class StudentPortalService(
    IRepository<Student> students,
    IRepository<User> users,
    IRepository<Role> roles,
    IRepository<UserRole> userRoles,
    IUnitOfWork unitOfWork,
    IPasswordHasherService passwordHasher,
    IValidator<CreatePortalAccountRequest> validator) : IStudentPortalService
{
    public async Task<PortalAccountDto> CreateAccountAsync(
        Guid studentId, CreatePortalAccountRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);

        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        if (student.UserId is not null)
            throw new ConflictException(ValidationMessages.L("This student already has a portal account.", "لدى الطالب حساب بوابة بالفعل."));

        var email = request.Email.Trim().ToLowerInvariant();
        if (await users.Query().AnyAsync(u => u.Email == email, ct))
            throw new ConflictException(ValidationMessages.L("An account with this email already exists.", "يوجد حساب بهذا البريد الإلكتروني بالفعل."));

        var user = new User
        {
            TenantId = student.TenantId,
            FirstName = student.FirstName,
            LastName = student.LastName,
            FirstNameAr = student.FirstNameAr,
            LastNameAr = student.LastNameAr,
            Email = email,
            PasswordHash = passwordHasher.Hash(request.Password)
        };
        await users.AddAsync(user, ct);

        var studentRole = await roles.Query().FirstAsync(r => r.Name == RoleNames.Student, ct);
        await userRoles.AddAsync(new UserRole { UserId = user.Id, RoleId = studentRole.Id }, ct);

        student.UserId = user.Id;
        await unitOfWork.SaveChangesAsync(ct);
        return new PortalAccountDto(student.Id, email, true);
    }

    public async Task<PortalAccountDto> GetAccountStatusAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        if (student.UserId is null)
            return new PortalAccountDto(student.Id, "", false);

        var email = await users.Query()
            .Where(u => u.Id == student.UserId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct);
        return new PortalAccountDto(student.Id, email ?? "", email is not null);
    }
}

public sealed class CreatePortalAccountRequestValidator : AbstractValidator<CreatePortalAccountRequest>
{
    public CreatePortalAccountRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .Matches("[A-Za-z]").WithMessage(_ => ValidationMessages.L(
                "Password must contain a letter.",
                "يجب أن تحتوي كلمة المرور على حرف."))
            .Matches("[0-9]").WithMessage(_ => ValidationMessages.L(
                "Password must contain a digit.",
                "يجب أن تحتوي كلمة المرور على رقم."));
    }
}
