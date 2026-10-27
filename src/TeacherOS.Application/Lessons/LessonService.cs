using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public interface ILessonService
{
    Task<PagedResult<LessonListItemDto>> GetPagedAsync(int page, int pageSize, Guid? courseId, Guid? groupId, bool? published, CancellationToken ct = default);
    Task<LessonDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<LessonDto> CreateAsync(CreateLessonRequest request, CancellationToken ct = default);
    Task<LessonDto> UpdateAsync(Guid id, UpdateLessonRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public sealed class LessonService(
    IRepository<Lesson> lessons,
    IRepository<LessonSession> lessonSessions,
    IRepository<Course> courses,
    IRepository<Group> groups,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    ISignedImageUrls imageUrls,
    IValidator<CreateLessonRequest> createValidator,
    IValidator<UpdateLessonRequest> updateValidator) : ILessonService
{
    public async Task<PagedResult<LessonListItemDto>> GetPagedAsync(
        int page, int pageSize, Guid? courseId, Guid? groupId, bool? published, CancellationToken ct = default)
    {
        var query = lessons.Query();
        if (courseId is not null) query = query.Where(l => l.CourseId == courseId);
        if (groupId is not null) query = query.Where(l => l.GroupId == groupId || l.Sessions.Any(s => s.GroupId == groupId));
        if (published is not null) query = query.Where(l => l.IsPublished == published);

        // The poster path never leaves the server: it is projected only to sign the image URL.
        var result = await query
            .OrderByDescending(l => l.LessonDateUtc ?? l.CreatedAtUtc)
            .Select(l => new
            {
                Item = new LessonListItemDto(
                    l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                    l.Title, l.Topic, l.LessonDateUtc, l.IsPublished, l.Resources.Count,
                    l.Sessions.OrderBy(s => s.SessionDateUtc).Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList()),
                l.PosterStoragePath
            })
            .ToPagedResultAsync(page, pageSize, ct);

        return new PagedResult<LessonListItemDto>(
            result.Items.Select(x => x.Item with
            {
                HasPoster = x.PosterStoragePath != null,
                PosterUrl = imageUrls.LessonPoster(x.Item.Id, x.PosterStoragePath)
            }).ToList(),
            result.Page, result.PageSize, result.TotalCount);
    }

    public async Task<LessonDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var row = await lessons.Query()
            .Where(l => l.Id == id)
            .Select(l => new
            {
                Dto = new LessonDto(
                    l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                    l.Title, l.Description, l.Summary, l.Topic, l.LessonDateUtc, l.IsPublished,
                    l.Resources.OrderBy(r => r.SortOrder).Select(r => new LessonResourceDto(
                        r.Id, r.ResourceType, r.FileName, r.ContentType, r.FileSizeBytes,
                        r.ExternalUrl, r.SortOrder, r.PdfStoredPath != null, null, r.MaxViews)).ToList(),
                    l.Sessions.OrderBy(s => s.SessionDateUtc).Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList()),
                l.PosterStoragePath
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Lesson), id);
        return row.Dto with
        {
            HasPoster = row.PosterStoragePath != null,
            PosterUrl = imageUrls.LessonPoster(row.Dto.Id, row.PosterStoragePath)
        };
    }

    public async Task<LessonDto> CreateAsync(CreateLessonRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var course = await courses.GetByIdAsync(request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);
        await EnsureGroupBelongsToCourse(request.GroupId, course.Id, ct);
        await EnsureSessionsBelongToCourse(request.Sessions, course.Id, ct);

        var lesson = new Lesson
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            CourseId = course.Id,
            GroupId = request.GroupId,
            Title = request.Title.Trim(),
            Description = request.Description,
            Summary = request.Summary,
            Topic = request.Topic,
            LessonDateUtc = request.LessonDateUtc,
            IsPublished = request.IsPublished
        };
        await lessons.AddAsync(lesson, ct);
        AddSessions(lesson, request.Sessions, request.GroupId, request.LessonDateUtc);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(lesson.Id, ct);
    }

    public async Task<LessonDto> UpdateAsync(Guid id, UpdateLessonRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);

        var lesson = await lessons.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Lesson), id);
        await EnsureGroupBelongsToCourse(request.GroupId, lesson.CourseId, ct);
        await EnsureSessionsBelongToCourse(request.Sessions, lesson.CourseId, ct);

        lesson.GroupId = request.GroupId;
        lesson.Title = request.Title.Trim();
        lesson.Description = request.Description;
        lesson.Summary = request.Summary;
        lesson.Topic = request.Topic;
        lesson.LessonDateUtc = request.LessonDateUtc;
        lesson.IsPublished = request.IsPublished;

        if (request.Sessions is not null)
            await SyncSessions(lesson, request.Sessions, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(nameof(Lesson), id);
        lessons.Remove(lesson);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task EnsureGroupBelongsToCourse(Guid? groupId, Guid courseId, CancellationToken ct)
    {
        if (groupId is null) return;
        var belongs = await groups.Query().AnyAsync(g => g.Id == groupId && g.CourseId == courseId, ct);
        if (!belongs)
            throw new NotFoundException(nameof(Group), groupId);
    }

    private async Task EnsureSessionsBelongToCourse(IReadOnlyList<LessonSessionRequest>? sessions, Guid courseId, CancellationToken ct)
    {
        if (sessions is null) return;
        if (sessions.Count != sessions.Select(s => s.GroupId).Distinct().Count())
            throw new ValidationException("Each group can only be scheduled once for a lesson.");
        foreach (var session in sessions)
            await EnsureGroupBelongsToCourse(session.GroupId, courseId, ct);
    }

    // Updates sessions in place: a group already scheduled keeps its row (only the date changes),
    // dropped groups are removed and new groups are inserted. New rows go through AddAsync because
    // their Guid key is pre-set, so EF would otherwise treat them as existing rows and UPDATE them.
    private async Task SyncSessions(Lesson lesson, IReadOnlyList<LessonSessionRequest> requested, CancellationToken ct)
    {
        var existing = await lessonSessions.Query().Where(s => s.LessonId == lesson.Id).ToListAsync(ct);
        var requestedByGroup = requested.ToDictionary(s => s.GroupId);

        foreach (var session in existing)
        {
            if (requestedByGroup.TryGetValue(session.GroupId, out var match))
                session.SessionDateUtc = match.SessionDateUtc;
            else
                lessonSessions.Remove(session);
        }

        foreach (var request in requested.Where(r => existing.All(s => s.GroupId != r.GroupId)))
        {
            var session = new LessonSession
            {
                TenantId = lesson.TenantId,
                LessonId = lesson.Id,
                GroupId = request.GroupId,
                SessionDateUtc = request.SessionDateUtc
            };
            lesson.Sessions.Add(session);
            await lessonSessions.AddAsync(session, ct);
        }
    }

    private void AddSessions(Lesson lesson, IReadOnlyList<LessonSessionRequest>? sessions, Guid? legacyGroupId, DateTime? legacyDate)
    {
        // Old API clients keep their single-group behavior. New clients send Sessions.
        var rows = sessions ?? (legacyGroupId is { } groupId
            ? [new LessonSessionRequest(groupId, legacyDate)]
            : []);
        foreach (var session in rows)
            lesson.Sessions.Add(new LessonSession
            {
                TenantId = lesson.TenantId,
                GroupId = session.GroupId,
                SessionDateUtc = session.SessionDateUtc
            });
    }
}

public sealed class CreateLessonRequestValidator : AbstractValidator<CreateLessonRequest>
{
    public CreateLessonRequestValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(4000);
        RuleFor(x => x.Summary).MaximumLength(4000);
        RuleFor(x => x.Topic).MaximumLength(200);
    }
}

public sealed class UpdateLessonRequestValidator : AbstractValidator<UpdateLessonRequest>
{
    public UpdateLessonRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(4000);
        RuleFor(x => x.Summary).MaximumLength(4000);
        RuleFor(x => x.Topic).MaximumLength(200);
    }
}
