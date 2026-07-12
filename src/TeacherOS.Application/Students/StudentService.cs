using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Students;

public interface IStudentService
{
    Task<PagedResult<StudentListItemDto>> GetPagedAsync(int page, int pageSize, string? search, bool? isActive, CancellationToken ct = default);
    Task<StudentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<StudentDto> CreateAsync(CreateStudentRequest request, CancellationToken ct = default);
    Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public sealed class StudentService(
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<CreateStudentRequest> createValidator,
    IValidator<UpdateStudentRequest> updateValidator) : IStudentService
{
    public async Task<PagedResult<StudentListItemDto>> GetPagedAsync(
        int page, int pageSize, string? search, bool? isActive, CancellationToken ct = default)
    {
        var query = students.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(s =>
                s.FirstName.Contains(term) ||
                s.LastName.Contains(term) ||
                (s.PhoneNumber != null && s.PhoneNumber.Contains(term)) ||
                (s.ExternalCode != null && s.ExternalCode.Contains(term)));
        }

        if (isActive is not null)
            query = query.Where(s => s.IsActive == isActive);

        return await query
            .OrderBy(s => s.FirstName).ThenBy(s => s.LastName)
            .Select(s => new StudentListItemDto(s.Id, s.FirstName + " " + s.LastName, s.GradeLevel, s.PhoneNumber, s.IsActive))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<StudentDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);
        return ToDto(student);
    }

    public async Task<StudentDto> CreateAsync(CreateStudentRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var student = new Student
        {
            TenantId = RequireTenant(),
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            GradeLevel = request.GradeLevel,
            PhoneNumber = request.PhoneNumber,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender,
            Notes = request.Notes,
            ExternalCode = request.ExternalCode,
            EnrollmentDateUtc = clock.UtcNow
        };

        await students.AddAsync(student, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(student);
    }

    public async Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);

        student.FirstName = request.FirstName.Trim();
        student.LastName = request.LastName.Trim();
        student.GradeLevel = request.GradeLevel;
        student.PhoneNumber = request.PhoneNumber;
        student.DateOfBirth = request.DateOfBirth;
        student.Gender = request.Gender;
        student.Notes = request.Notes;
        student.ExternalCode = request.ExternalCode;
        student.IsActive = request.IsActive;

        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(student);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Student), id);

        students.Remove(student); // converted to soft delete by the persistence layer
        await unitOfWork.SaveChangesAsync(ct);
    }

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

    private static StudentDto ToDto(Student s) => new(
        s.Id, s.FirstName, s.LastName, s.FullName, s.GradeLevel, s.PhoneNumber,
        s.DateOfBirth, s.Gender, s.Notes, s.ExternalCode, s.IsActive, s.EnrollmentDateUtc);
}
