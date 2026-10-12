using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Assessments;

namespace TeacherOS.Application.Assessments;

/// <summary>A photo attached to an answer: its id plus a short-lived tokened stream URL.</summary>
public sealed record AnswerPhotoDto(Guid Id, string Url);

/// <summary>What an <see cref="AnswerPhoto"/> is attached to: one question of an exam attempt,
/// or a student's homework for an assignment.</summary>
public readonly record struct AnswerPhotoOwner(Guid? ExamAttemptId, Guid? ExamQuestionId, Guid? AssignmentId)
{
    public static AnswerPhotoOwner ExamAnswer(Guid attemptId, Guid questionId) => new(attemptId, questionId, null);
    public static AnswerPhotoOwner Homework(Guid assignmentId) => new(null, null, assignmentId);
}

/// <summary>
/// Storage of the photos students attach to their answers. WHO may attach or remove one, and
/// when, is decided by the exam-attempt and assignment services; this class only knows how a
/// photo is checked, stored, listed and served. Same trust model as every other upload: the
/// extension picks the content type, the magic bytes must agree, the file lives in private
/// storage under a random name, and it is reached only through a tokened URL.
/// </summary>
public sealed class AnswerPhotoStore(
    IRepository<AnswerPhoto> photos,
    IFileStorage fileStorage,
    IStreamTokenService streamTokens,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IOptions<AppOptions> appOptions)
{
    public const long MaxPhotoBytes = 5 * 1024 * 1024;
    public const int MaxPerExamAnswer = 4;
    /// <summary>Homework is often several handwritten pages.</summary>
    public const int MaxPerAssignment = 8;
    private const string StorageCategory = "answer-photos";

    /// <summary>Allowed photo types with their trusted content types (never the client's header).</summary>
    private static readonly Dictionary<string, string> PhotoContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
        };

    // Same lifetime as question figures: URLs are re-issued on every fetch.
    private TimeSpan GrantLifetime => TimeSpan.FromHours(Math.Max(1, appOptions.Value.LessonGrantHours));

    public async Task<AnswerPhotoDto> AddAsync(
        Guid tenantId, Guid studentId, AnswerPhotoOwner owner, FileUpload upload, int maxPhotos,
        CancellationToken ct = default)
    {
        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrEmpty(extension) || !PhotoContentTypes.TryGetValue(extension, out var contentType))
            throw new ConflictException(ValidationMessages.L(
                "The photo must be a JPG, PNG or WebP image.",
                "يجب أن تكون الصورة بصيغة JPG أو PNG أو WebP."));
        if (upload.Length <= 0 || upload.Length > MaxPhotoBytes)
            throw TooLargeOrEmpty();

        var existing = await Owned(owner, studentId).Select(p => p.SortOrder).ToListAsync(ct);
        if (existing.Count >= maxPhotos)
            throw new ConflictException(ValidationMessages.L(
                $"An answer can have at most {maxPhotos} photos.",
                $"يمكن إرفاق {maxPhotos} صور كحد أقصى مع الإجابة."));

        // Buffer first: the signature is checked before a single byte reaches storage, and the
        // declared length is never trusted over what was actually sent.
        using var buffer = new MemoryStream();
        await upload.Content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0 || buffer.Length > MaxPhotoBytes)
            throw TooLargeOrEmpty();
        if (!ImageSignature.Matches(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), contentType))
            throw new ConflictException(ValidationMessages.L(
                "The file is not a valid image.", "الملف ليس صورة صالحة."));

        buffer.Position = 0;
        var storedPath = await fileStorage.SaveAsync(StorageCategory, extension, buffer, ct);
        var photo = new AnswerPhoto
        {
            TenantId = tenantId,
            StudentId = studentId,
            ExamAttemptId = owner.ExamAttemptId,
            ExamQuestionId = owner.ExamQuestionId,
            AssignmentId = owner.AssignmentId,
            StoragePath = storedPath,
            SortOrder = existing.Count == 0 ? 1 : existing.Max() + 1,
        };
        try
        {
            await photos.AddAsync(photo, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            // The file is already on disk but no row references it; delete it so a failed
            // or cancelled save never leaks storage.
            fileStorage.Delete(storedPath);
            throw;
        }
        return ToDto(photo);
    }

    // The two lookups that guard a removal: a photo is only ever found through its student and
    // the attempt / assignment it was attached to, so nobody reaches another's photo by its id.

    public Task<AnswerPhoto?> FindInAttemptAsync(Guid photoId, Guid attemptId, Guid studentId, CancellationToken ct = default) =>
        photos.Query().FirstOrDefaultAsync(
            p => p.Id == photoId && p.ExamAttemptId == attemptId && p.StudentId == studentId, ct);

    public Task<AnswerPhoto?> FindInHomeworkAsync(Guid photoId, Guid assignmentId, Guid studentId, CancellationToken ct = default) =>
        photos.Query().FirstOrDefaultAsync(
            p => p.Id == photoId && p.AssignmentId == assignmentId && p.StudentId == studentId, ct);

    public async Task RemoveAsync(AnswerPhoto photo, CancellationToken ct = default)
    {
        photos.Remove(photo);
        await unitOfWork.SaveChangesAsync(ct);
        // Only once the row is gone: every photo has its own file, nothing else can share it.
        fileStorage.Delete(photo.StoragePath);
    }

    /// <summary>An attempt's photos, keyed by the question they answer.</summary>
    public async Task<ILookup<Guid, AnswerPhotoDto>> ForAttemptAsync(Guid attemptId, CancellationToken ct = default)
    {
        var rows = await photos.Query()
            .Where(p => p.ExamAttemptId == attemptId)
            .OrderBy(p => p.SortOrder)
            .ToListAsync(ct);
        return rows.ToLookup(p => p.ExamQuestionId!.Value, ToDto);
    }

    /// <summary>The questions of an attempt the student answered (also) with a photo.</summary>
    public async Task<HashSet<Guid>> QuestionsWithPhotosAsync(Guid attemptId, CancellationToken ct = default)
    {
        var ids = await photos.Query()
            .Where(p => p.ExamAttemptId == attemptId)
            .Select(p => p.ExamQuestionId!.Value)
            .Distinct()
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>An assignment's homework photos, keyed by student.</summary>
    public async Task<ILookup<Guid, AnswerPhotoDto>> ForAssignmentAsync(Guid assignmentId, CancellationToken ct = default)
    {
        var rows = await photos.Query()
            .Where(p => p.AssignmentId == assignmentId)
            .OrderBy(p => p.SortOrder)
            .ToListAsync(ct);
        return rows.ToLookup(p => p.StudentId, ToDto);
    }

    /// <summary>One student's homework photos, keyed by assignment.</summary>
    public async Task<ILookup<Guid, AnswerPhotoDto>> ForStudentHomeworkAsync(Guid studentId, CancellationToken ct = default)
    {
        var rows = await photos.Query()
            .Where(p => p.StudentId == studentId && p.AssignmentId != null)
            .OrderBy(p => p.SortOrder)
            .ToListAsync(ct);
        return rows.ToLookup(p => p.AssignmentId!.Value, ToDto);
    }

    public Task<bool> AnyForHomeworkAsync(Guid assignmentId, Guid studentId, CancellationToken ct = default) =>
        Owned(AnswerPhotoOwner.Homework(assignmentId), studentId).AnyAsync(ct);

    /// <summary>Resolves a photo request authorized by its stream token (img elements can't send JWTs).</summary>
    public async Task<ResourceStream> OpenStreamAsync(Guid photoId, string token, CancellationToken ct = default)
    {
        var validation = streamTokens.Validate(token, photoId);
        if (!validation.IsValid)
            throw new AuthenticationFailedException(validation.FailureReason ?? "Stream token is invalid.");

        // The token is the authorization here, so the lookup must ignore the per-request
        // tenant filter (an image request carries no tenant claim) and serve the stored file only.
        var photo = await photos.Query().IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == photoId, ct)
            ?? throw new NotFoundException(nameof(AnswerPhoto), photoId);
        if (!fileStorage.Exists(photo.StoragePath))
            throw new NotFoundException(nameof(AnswerPhoto), photoId);

        // Content type from the stored extension via the trusted map, never a client header.
        var contentType = PhotoContentTypes.TryGetValue(Path.GetExtension(photo.StoragePath), out var known)
            ? known
            : "application/octet-stream";

        return new ResourceStream(
            fileStorage.GetPhysicalPath(photo.StoragePath),
            contentType,
            Path.GetFileName(photo.StoragePath));
    }

    private IQueryable<AnswerPhoto> Owned(AnswerPhotoOwner owner, Guid studentId) =>
        photos.Query().Where(p =>
            p.StudentId == studentId &&
            p.ExamAttemptId == owner.ExamAttemptId &&
            p.ExamQuestionId == owner.ExamQuestionId &&
            p.AssignmentId == owner.AssignmentId);

    /// <summary>The storage path itself never appears in a DTO — only a tokened URL for the CURRENT user.</summary>
    private AnswerPhotoDto ToDto(AnswerPhoto photo)
    {
        var token = streamTokens.Issue(photo.Id, currentUser.UserId ?? Guid.Empty, GrantLifetime);
        return new AnswerPhotoDto(
            photo.Id, $"/api/v1/answer-photos/{photo.Id}/stream?token={Uri.EscapeDataString(token)}");
    }

    private static ConflictException TooLargeOrEmpty() => new(ValidationMessages.L(
        "The photo is empty or exceeds the 5 MB limit.",
        "الصورة فارغة أو تتجاوز الحد الأقصى 5 ميجابايت."));
}
