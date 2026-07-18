using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Academics;

public interface IGroupService
{
    Task<PagedResult<GroupDto>> GetPagedAsync(int page, int pageSize, Guid? courseId, string? search, CancellationToken ct = default);
    Task<GroupDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<GroupDto> CreateAsync(CreateGroupRequest request, CancellationToken ct = default);
    Task<GroupDto> UpdateAsync(Guid id, UpdateGroupRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<EnrollStudentsResult> EnrollStudentsAsync(Guid groupId, EnrollStudentsRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<GroupStudentDto>> GetStudentsAsync(Guid groupId, CancellationToken ct = default);
    Task RemoveStudentAsync(Guid groupId, Guid studentId, CancellationToken ct = default);
}

public sealed class GroupService(
    IRepository<Group> groups,
    IRepository<Course> courses,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<CreateGroupRequest> createValidator,
    IValidator<UpdateGroupRequest> updateValidator,
    IValidator<EnrollStudentsRequest> enrollValidator) : IGroupService
{
    public async Task<PagedResult<GroupDto>> GetPagedAsync(
        int page, int pageSize, Guid? courseId, string? search, CancellationToken ct = default)
    {
        var query = groups.Query();

        if (courseId is not null)
            query = query.Where(g => g.CourseId == courseId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(g => g.Name.Contains(term) || g.Course!.Title.Contains(term));
        }

        return await query
            .OrderBy(g => g.Course!.Title).ThenBy(g => g.Name)
            .Select(Projection)
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<GroupDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await groups.Query()
            .Where(g => g.Id == id)
            .Select(Projection)
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(nameof(Group), id);

    public async Task<GroupDto> CreateAsync(CreateGroupRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var course = await courses.GetByIdAsync(request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);

        var group = new Group
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            CourseId = course.Id,
            Name = request.Name.Trim(),
            Capacity = request.Capacity,
            ScheduleSummary = request.ScheduleSummary
        };
        await groups.AddAsync(group, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(group.Id, ct);
    }

    public async Task<GroupDto> UpdateAsync(Guid id, UpdateGroupRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var group = await groups.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Group), id);

        group.Name = request.Name.Trim();
        group.Capacity = request.Capacity;
        group.ScheduleSummary = request.ScheduleSummary;
        group.IsActive = request.IsActive;

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var group = await groups.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Group), id);

        groups.Remove(group);
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Bulk enrollment. Already-enrolled students are skipped (idempotent); students
    /// outside the tenant are rejected; the group's capacity is enforced atomically.
    /// </summary>
    public async Task<EnrollStudentsResult> EnrollStudentsAsync(
        Guid groupId, EnrollStudentsRequest request, CancellationToken ct = default)
    {
        await enrollValidator.ValidateAndThrowAsync(request, ct);

        var group = await groups.GetByIdAsync(groupId, ct)
            ?? throw new NotFoundException(nameof(Group), groupId);

        var requestedIds = request.StudentIds.Distinct().ToList();

        // Tenant scope applies here: foreign student ids simply don't come back.
        var validIds = await students.Query()
            .Where(s => requestedIds.Contains(s.Id))
            .Select(s => s.Id)
            .ToListAsync(ct);
        var missing = requestedIds.Except(validIds).ToList();
        if (missing.Count > 0)
            throw new NotFoundException(nameof(Student), missing[0]);

        var alreadyEnrolled = await enrollments.Query()
            .Where(e => e.GroupId == groupId && validIds.Contains(e.StudentId))
            .ToListAsync(ct);

        var toEnroll = validIds.Except(alreadyEnrolled.Select(e => e.StudentId)).ToList();

        // Re-activate dropped enrollments instead of duplicating rows.
        var reactivated = 0;
        foreach (var enrollment in alreadyEnrolled.Where(e => e.Status != GroupStudentStatus.Active))
        {
            enrollment.Status = GroupStudentStatus.Active;
            enrollment.EnrolledAtUtc = clock.UtcNow;
            reactivated++;
        }

        if (group.Capacity is { } capacity)
        {
            var activeCount = await enrollments.Query()
                .CountAsync(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active, ct);
            if (activeCount + toEnroll.Count + reactivated > capacity)
                throw new ConflictException(ValidationMessages.L(
                    $"Group capacity is {capacity}; this enrollment would exceed it.",
                    $"سعة المجموعة {capacity}؛ وهذا التسجيل سيتجاوزها."));
        }

        foreach (var studentId in toEnroll)
        {
            await enrollments.AddAsync(new GroupStudent
            {
                GroupId = groupId,
                StudentId = studentId,
                EnrolledAtUtc = clock.UtcNow
            }, ct);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return new EnrollStudentsResult(
            toEnroll.Count + reactivated,
            requestedIds.Count - toEnroll.Count - reactivated);
    }

    public async Task<IReadOnlyList<GroupStudentDto>> GetStudentsAsync(Guid groupId, CancellationToken ct = default)
    {
        _ = await groups.GetByIdAsync(groupId, ct) ?? throw new NotFoundException(nameof(Group), groupId);

        return await enrollments.Query()
            .Where(e => e.GroupId == groupId)
            .OrderBy(e => e.Student!.FirstName).ThenBy(e => e.Student!.LastName)
            .Select(e => new GroupStudentDto(
                e.StudentId,
                e.Student!.FirstName + " " + e.Student.LastName,
                e.Student.FirstNameAr + " " + e.Student.LastNameAr,
                e.Student.GradeLevel,
                e.Status,
                e.EnrolledAtUtc))
            .ToListAsync(ct);
    }

    public async Task RemoveStudentAsync(Guid groupId, Guid studentId, CancellationToken ct = default)
    {
        _ = await groups.GetByIdAsync(groupId, ct) ?? throw new NotFoundException(nameof(Group), groupId);

        var enrollment = await enrollments.Query()
            .FirstOrDefaultAsync(e => e.GroupId == groupId && e.StudentId == studentId, ct)
            ?? throw new NotFoundException("Enrollment", studentId);

        // Keep the history: mark dropped rather than deleting the row.
        enrollment.Status = GroupStudentStatus.Dropped;
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>Shared EF-translatable projection (expression tree, not a method call).</summary>
    private static readonly System.Linq.Expressions.Expression<Func<Group, GroupDto>> Projection =
        g => new GroupDto(
            g.Id, g.CourseId, g.Course!.Title, g.Name, g.Capacity, g.ScheduleSummary,
            g.IsActive, g.Enrollments.Count(e => e.Status == GroupStudentStatus.Active));
}
