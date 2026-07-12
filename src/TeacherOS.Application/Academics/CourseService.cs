using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;

namespace TeacherOS.Application.Academics;

public interface ICourseService
{
    Task<PagedResult<CourseDto>> GetPagedAsync(int page, int pageSize, string? search, Guid? subjectId, CancellationToken ct = default);
    Task<CourseDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<CourseDto> CreateAsync(CreateCourseRequest request, CancellationToken ct = default);
    Task<CourseDto> UpdateAsync(Guid id, UpdateCourseRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public sealed class CourseService(
    IRepository<Course> courses,
    IRepository<Subject> subjects,
    IRepository<Group> groups,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<CreateCourseRequest> createValidator,
    IValidator<UpdateCourseRequest> updateValidator) : ICourseService
{
    public async Task<PagedResult<CourseDto>> GetPagedAsync(
        int page, int pageSize, string? search, Guid? subjectId, CancellationToken ct = default)
    {
        var query = courses.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.Title.Contains(term));
        }
        if (subjectId is not null)
            query = query.Where(c => c.SubjectId == subjectId);

        return await query
            .OrderBy(c => c.Title)
            .Select(c => new CourseDto(
                c.Id, c.SubjectId, c.Subject!.Name, c.Title, c.Description, c.GradeLevel,
                c.IsActive, c.Groups.Count(g => !g.IsDeleted)))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<CourseDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await courses.Query()
            .Where(c => c.Id == id)
            .Select(c => new CourseDto(
                c.Id, c.SubjectId, c.Subject!.Name, c.Title, c.Description, c.GradeLevel,
                c.IsActive, c.Groups.Count(g => !g.IsDeleted)))
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(nameof(Course), id);

    public async Task<CourseDto> CreateAsync(CreateCourseRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        // Tenant-scoped lookup: a foreign subject id surfaces as 404, not a data leak.
        var subject = await subjects.GetByIdAsync(request.SubjectId, ct)
            ?? throw new NotFoundException(nameof(Subject), request.SubjectId);

        var course = new Course
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            SubjectId = subject.Id,
            Title = request.Title.Trim(),
            Description = request.Description,
            GradeLevel = request.GradeLevel
        };
        await courses.AddAsync(course, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new CourseDto(course.Id, subject.Id, subject.Name, course.Title,
            course.Description, course.GradeLevel, course.IsActive, 0);
    }

    public async Task<CourseDto> UpdateAsync(Guid id, UpdateCourseRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var course = await courses.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Course), id);
        var subject = await subjects.GetByIdAsync(request.SubjectId, ct)
            ?? throw new NotFoundException(nameof(Subject), request.SubjectId);

        course.SubjectId = subject.Id;
        course.Title = request.Title.Trim();
        course.Description = request.Description;
        course.GradeLevel = request.GradeLevel;
        course.IsActive = request.IsActive;

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var course = await courses.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Course), id);

        var hasGroups = await groups.Query().AnyAsync(g => g.CourseId == id, ct);
        if (hasGroups)
            throw new ConflictException(ValidationMessages.L("Delete or archive the course's groups first.", "احذف مجموعات الكورس أو أرشفها أولًا."));

        courses.Remove(course);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
