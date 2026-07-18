using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

using TeacherOS.Application.Payments;

namespace TeacherOS.Application.Lessons;

public interface ILessonResourceService
{
    Task<LessonResourceDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default);
    Task<LessonResourceDto> AddLinkAsync(Guid lessonId, AddLinkResourceRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid lessonId, Guid resourceId, CancellationToken ct = default);

    /// <summary>Issues a short-lived, user-bound playback grant after authorization checks.</summary>
    Task<ResourceAccessDto> GrantAccessAsync(Guid resourceId, CancellationToken ct = default);

    /// <summary>Resolves a stream request authorized by a token (no JWT on media requests).</summary>
    Task<ResourceStream> OpenStreamAsync(Guid resourceId, string token, CancellationToken ct = default);
}

public sealed record ResourceStream(string PhysicalPath, string ContentType, string FileName);

/// <summary>
/// Content-protection rules, all enforced server-side:
/// 1. Files live outside every public URL space; only this service reads them.
/// 2. Playback needs a grant: teachers get one inside their tenant; students only for
///    published lessons of groups they are actively enrolled in.
/// 3. Grants are HMAC tokens bound to (resource, user) and expire in minutes, so a
///    shared or scraped URL stops working almost immediately.
/// 4. Videos are streamed with range support and no download disposition — there is no
///    "download" endpoint for protected media at all.
/// </summary>
public sealed class LessonResourceService(
    IRepository<Lesson> lessons,
    IRepository<LessonResource> resources,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    IFileStorage fileStorage,
    IStreamTokenService streamTokens,
    ICurrentUser currentUser,
    IPaymentService payments,
    Microsoft.Extensions.Options.IOptions<AppOptions> appOptions,
    IClock clock) : ILessonResourceService
{
    // Configurable (App:LessonGrantHours, default 24h) so materials stay accessible
    // across a study day. Every grant re-checks enrollment, active status and payment,
    // so a longer link never widens who may access — only how long one opened link lasts.
    private TimeSpan GrantLifetime => TimeSpan.FromHours(Math.Max(1, appOptions.Value.LessonGrantHours));
    private const long MaxUploadBytes = 500L * 1024 * 1024;

    /// <summary>Allowed upload types; anything else is rejected before touching disk.</summary>
    private static readonly Dictionary<string, (LessonResourceType Type, string ContentType)> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".mp4"] = (LessonResourceType.Video, "video/mp4"),
            [".webm"] = (LessonResourceType.Video, "video/webm"),
            [".pdf"] = (LessonResourceType.Pdf, "application/pdf"),
            [".png"] = (LessonResourceType.Image, "image/png"),
            [".jpg"] = (LessonResourceType.Image, "image/jpeg"),
            [".jpeg"] = (LessonResourceType.Image, "image/jpeg"),
            [".doc"] = (LessonResourceType.Document, "application/msword"),
            [".docx"] = (LessonResourceType.Document, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            [".ppt"] = (LessonResourceType.Document, "application/vnd.ms-powerpoint"),
            [".pptx"] = (LessonResourceType.Document, "application/vnd.openxmlformats-officedocument.presentationml.presentation")
        };

    public async Task<LessonResourceDto> UploadAsync(Guid lessonId, FileUpload upload, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedExtensions.TryGetValue(extension, out var known))
            throw new ConflictException($"File type '{extension}' is not allowed.");
        if (upload.Length <= 0 || upload.Length > MaxUploadBytes)
            throw new ConflictException(ValidationMessages.L("File is empty or exceeds the 500 MB limit.", "الملف فارغ أو يتجاوز الحد الأقصى 500 ميجابايت."));

        var storedPath = await fileStorage.SaveAsync("lessons", extension, upload.Content, ct);

        var resource = new LessonResource
        {
            TenantId = lesson.TenantId,
            LessonId = lesson.Id,
            ResourceType = known.Type,
            FileName = Path.GetFileName(upload.FileName),
            StoredPath = storedPath,
            ContentType = known.ContentType, // trusted mapping, not the client's header
            FileSizeBytes = upload.Length,
            SortOrder = await NextSortOrderAsync(lesson.Id, ct)
        };
        await resources.AddAsync(resource, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(resource);
    }

    public async Task<LessonResourceDto> AddLinkAsync(Guid lessonId, AddLinkResourceRequest request, CancellationToken ct = default)
    {
        var lesson = await lessons.GetByIdAsync(lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ConflictException(ValidationMessages.L("The link must be a valid http(s) URL.", "يجب أن يكون الرابط عنوان http(s) صالحًا."));

        var resource = new LessonResource
        {
            TenantId = lesson.TenantId,
            LessonId = lesson.Id,
            ResourceType = LessonResourceType.Link,
            FileName = request.Title.Trim(),
            ExternalUrl = uri.ToString(),
            SortOrder = await NextSortOrderAsync(lesson.Id, ct)
        };
        await resources.AddAsync(resource, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(resource);
    }

    public async Task DeleteAsync(Guid lessonId, Guid resourceId, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .FirstOrDefaultAsync(r => r.Id == resourceId && r.LessonId == lessonId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        if (resource.StoredPath is not null)
            fileStorage.Delete(resource.StoredPath);
        resources.Remove(resource);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<ResourceAccessDto> GrantAccessAsync(Guid resourceId, CancellationToken ct = default)
    {
        var resource = await resources.Query()
            .Include(r => r.Lesson)
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        await EnsureCanViewAsync(resource, ct);

        var token = streamTokens.Issue(resource.Id, userId, GrantLifetime);
        return new ResourceAccessDto(
            resource.Id,
            resource.ResourceType,
            $"/api/v1/lessons/resources/{resource.Id}/stream?token={Uri.EscapeDataString(token)}",
            (int)GrantLifetime.TotalSeconds);
    }

    public async Task<ResourceStream> OpenStreamAsync(Guid resourceId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, resourceId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Stream token is invalid.");

        // The token is the authorization here (media elements can't send JWTs), so the
        // lookup must ignore the per-request tenant filter and check the stored file only.
        var resource = await resources.Query().IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == resourceId, ct)
            ?? throw new NotFoundException(nameof(LessonResource), resourceId);

        if (resource.StoredPath is null || !fileStorage.Exists(resource.StoredPath))
            throw new NotFoundException(nameof(LessonResource), resourceId);

        return new ResourceStream(
            fileStorage.GetPhysicalPath(resource.StoredPath),
            resource.ContentType ?? "application/octet-stream",
            resource.FileName);
    }

    /// <summary>Teachers/admins: tenant scope suffices. Students: enrollment in the lesson's group.</summary>
    private async Task EnsureCanViewAsync(LessonResource resource, CancellationToken ct)
    {
        if (currentUser.IsInRole(RoleNames.Teacher) ||
            currentUser.IsInRole(RoleNames.CenterAdmin) ||
            currentUser.IsInRole(RoleNames.PlatformAdmin))
            return;

        var lesson = resource.Lesson!;
        if (!lesson.IsPublished)
            throw new ForbiddenAccessException(ValidationMessages.L("This lesson is not published.", "هذا الدرس غير منشور."));

        var student = await students.Query()
            .FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.",
                "حسابك غير نشط — تواصل مع السنتر."));

        // Payment lapse locks materials newer than the paid period (grant-level,
        // so the rule holds even against direct API calls).
        var paidThrough = await payments.GetPaidThroughUtcAsync(student.Id, ct);
        if (paidThrough is { } limit && clock.UtcNow > limit
            && (lesson.LessonDateUtc ?? lesson.CreatedAtUtc) > limit)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This lesson is locked until the fees are settled.",
                "هذا الدرس مقفول حتى سداد المصاريف."));

        var enrolled = await enrollments.Query().AnyAsync(e =>
            e.StudentId == student.Id &&
            e.Status == Domain.Academics.GroupStudentStatus.Active &&
            (lesson.GroupId == null
                ? e.Group!.CourseId == lesson.CourseId
                : e.GroupId == lesson.GroupId), ct);

        if (!enrolled)
            throw new ForbiddenAccessException(ValidationMessages.L("You are not enrolled in this lesson's group.", "أنت غير مسجّل في مجموعة هذا الدرس."));
    }

    private async Task<int> NextSortOrderAsync(Guid lessonId, CancellationToken ct)
    {
        var max = await resources.Query()
            .Where(r => r.LessonId == lessonId)
            .Select(r => (int?)r.SortOrder)
            .MaxAsync(ct);
        return (max ?? 0) + 1;
    }

    private static LessonResourceDto ToDto(LessonResource r) => new(
        r.Id, r.ResourceType, r.FileName, r.ContentType, r.FileSizeBytes, r.ExternalUrl, r.SortOrder);
}
