using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Parents;

public sealed record CreateParentRequest(
    string FirstName, string LastName, string? PhoneNumber, string? Email, string? PreferredContactMethod, string? Notes);

public sealed record UpdateParentRequest(
    string FirstName, string LastName, string? PhoneNumber, string? Email, string? PreferredContactMethod, string? Notes);

/// <summary>A student linked to a parent, with the relationship metadata.</summary>
public sealed record ChildDto(
    Guid StudentId, string FullName, string? FullNameAr, string? GradeLevel, RelationshipType RelationshipType, bool IsPrimaryContact);

public sealed record ParentDto(
    Guid Id, string FullName, string FirstName, string LastName,
    string? PhoneNumber, string? Email, string? PreferredContactMethod, string? Notes);

public sealed record LinkParentRequest(RelationshipType RelationshipType, bool IsPrimaryContact);

public sealed class CreateParentRequestValidator : AbstractValidator<CreateParentRequest>
{
    public CreateParentRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

public sealed class UpdateParentRequestValidator : AbstractValidator<UpdateParentRequest>
{
    public UpdateParentRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

public interface IParentService
{
    Task<PagedResult<ParentDto>> GetPagedAsync(int page, int pageSize, string? search, CancellationToken ct = default);
    Task<ParentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<ParentDto> CreateAsync(CreateParentRequest request, CancellationToken ct = default);
    Task<ParentDto> UpdateAsync(Guid id, UpdateParentRequest request, CancellationToken ct = default);
    Task LinkToStudentAsync(Guid studentId, Guid parentId, LinkParentRequest request, CancellationToken ct = default);
    Task UnlinkFromStudentAsync(Guid studentId, Guid parentId, CancellationToken ct = default);
    Task<IReadOnlyList<ParentDto>> GetForStudentAsync(Guid studentId, CancellationToken ct = default);
    Task<IReadOnlyList<ChildDto>> GetChildrenAsync(Guid parentId, CancellationToken ct = default);
}

public sealed class ParentService(
    IRepository<Parent> parents,
    IRepository<Student> students,
    IRepository<StudentParent> links,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<CreateParentRequest> createValidator,
    IValidator<UpdateParentRequest> updateValidator) : IParentService
{
    public async Task<PagedResult<ParentDto>> GetPagedAsync(int page, int pageSize, string? search, CancellationToken ct = default)
    {
        var query = parents.Query();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(p => p.FirstName.Contains(term) || p.LastName.Contains(term)
                || (p.PhoneNumber != null && p.PhoneNumber.Contains(term)));
        }

        return await query
            .OrderBy(p => p.FirstName).ThenBy(p => p.LastName)
            .Select(p => new ParentDto(p.Id, p.FirstName + " " + p.LastName, p.FirstName, p.LastName,
                p.PhoneNumber, p.Email, p.PreferredContactMethod, p.Notes))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<ParentDto> CreateAsync(CreateParentRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var parent = new Parent
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            PhoneNumber = request.PhoneNumber,
            Email = request.Email?.Trim().ToLowerInvariant(),
            PreferredContactMethod = request.PreferredContactMethod,
            Notes = request.Notes
        };
        await parents.AddAsync(parent, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(parent);
    }

    public async Task<ParentDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var parent = await parents.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Parent), id);
        return ToDto(parent);
    }

    public async Task<ParentDto> UpdateAsync(Guid id, UpdateParentRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var parent = await parents.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Parent), id);

        parent.FirstName = request.FirstName.Trim();
        parent.LastName = request.LastName.Trim();
        parent.PhoneNumber = request.PhoneNumber;
        parent.Email = request.Email?.Trim().ToLowerInvariant();
        parent.PreferredContactMethod = request.PreferredContactMethod;
        parent.Notes = request.Notes;

        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(parent);
    }

    public async Task UnlinkFromStudentAsync(Guid studentId, Guid parentId, CancellationToken ct = default)
    {
        _ = await students.GetByIdAsync(studentId, ct) ?? throw new NotFoundException(nameof(Student), studentId);

        var link = await links.Query()
            .FirstOrDefaultAsync(l => l.StudentId == studentId && l.ParentId == parentId, ct)
            ?? throw new NotFoundException("Parent link", parentId);

        links.Remove(link);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ChildDto>> GetChildrenAsync(Guid parentId, CancellationToken ct = default)
    {
        _ = await parents.GetByIdAsync(parentId, ct) ?? throw new NotFoundException(nameof(Parent), parentId);

        return await links.Query()
            .Where(l => l.ParentId == parentId)
            .Join(students.Query(), l => l.StudentId, s => s.Id, (l, s) => new ChildDto(
                s.Id, s.FirstName + " " + s.LastName, s.FirstNameAr + " " + s.LastNameAr, s.GradeLevel, l.RelationshipType, l.IsPrimaryContact))
            .ToListAsync(ct);
    }

    public async Task LinkToStudentAsync(Guid studentId, Guid parentId, LinkParentRequest request, CancellationToken ct = default)
    {
        // Both lookups run through tenant-scoped filters, so cross-tenant ids surface as 404.
        var student = await students.GetByIdAsync(studentId, ct) ?? throw new NotFoundException(nameof(Student), studentId);
        _ = await parents.GetByIdAsync(parentId, ct) ?? throw new NotFoundException(nameof(Parent), parentId);

        var exists = await links.Query().AnyAsync(l => l.StudentId == studentId && l.ParentId == parentId, ct);
        if (exists)
            throw new ConflictException(ValidationMessages.L("This parent is already linked to the student.", "ولي الأمر مرتبط بهذا الطالب بالفعل."));

        await links.AddAsync(new StudentParent
        {
            TenantId = student.TenantId,
            StudentId = studentId,
            ParentId = parentId,
            RelationshipType = request.RelationshipType,
            IsPrimaryContact = request.IsPrimaryContact
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ParentDto>> GetForStudentAsync(Guid studentId, CancellationToken ct = default)
    {
        _ = await students.GetByIdAsync(studentId, ct) ?? throw new NotFoundException(nameof(Student), studentId);

        return await links.Query()
            .Where(l => l.StudentId == studentId)
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => new ParentDto(
                p.Id, p.FirstName + " " + p.LastName, p.FirstName, p.LastName,
                p.PhoneNumber, p.Email, p.PreferredContactMethod, p.Notes))
            .ToListAsync(ct);
    }

    private static ParentDto ToDto(Parent p) => new(
        p.Id, p.FullName, p.FirstName, p.LastName, p.PhoneNumber, p.Email, p.PreferredContactMethod, p.Notes);
}
