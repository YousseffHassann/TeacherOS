using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;

namespace TeacherOS.Application.Academics;

public interface ISubjectService
{
    Task<IReadOnlyList<SubjectDto>> ListAsync(CancellationToken ct = default);
    Task<SubjectDto> CreateAsync(CreateSubjectRequest request, CancellationToken ct = default);
}

public sealed class SubjectService(
    IRepository<Subject> subjects,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<CreateSubjectRequest> createValidator) : ISubjectService
{
    public async Task<IReadOnlyList<SubjectDto>> ListAsync(CancellationToken ct = default) =>
        await subjects.Query()
            .OrderBy(s => s.Name)
            .Select(s => new SubjectDto(s.Id, s.Name, s.Description))
            .ToListAsync(ct);

    public async Task<SubjectDto> CreateAsync(CreateSubjectRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var name = request.Name.Trim();
        if (await subjects.Query().AnyAsync(s => s.Name == name, ct))
            throw new ConflictException(ValidationMessages.L($"A subject named '{name}' already exists.", $"توجد مادة باسم '{name}' بالفعل."));

        var subject = new Subject
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            Name = name,
            Description = request.Description
        };
        await subjects.AddAsync(subject, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return new SubjectDto(subject.Id, subject.Name, subject.Description);
    }
}
