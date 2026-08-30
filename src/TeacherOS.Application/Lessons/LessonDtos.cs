using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public sealed record LessonSessionRequest(Guid GroupId, DateTime? SessionDateUtc);
public sealed record LessonSessionDto(Guid Id, Guid GroupId, string GroupName, DateTime? SessionDateUtc);

public sealed record CreateLessonRequest(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonSessionRequest>? Sessions = null);

public sealed record UpdateLessonRequest(
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonSessionRequest>? Sessions = null);

public sealed record LessonListItemDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    Guid? GroupId,
    string? GroupName,
    string Title,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    int ResourceCount,
    IReadOnlyList<LessonSessionDto>? Sessions = null,
    // Student portal only: an earlier lesson's quiz has not been passed yet.
    bool IsLocked = false,
    string? LockedByExamTitle = null);

public sealed record LessonDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    Guid? GroupId,
    string? GroupName,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished,
    IReadOnlyList<LessonResourceDto> Resources,
    IReadOnlyList<LessonSessionDto>? Sessions = null);

public sealed record LessonResourceDto(
    Guid Id,
    LessonResourceType ResourceType,
    string FileName,
    string? ContentType,
    long? FileSizeBytes,
    string? ExternalUrl,
    int SortOrder,
    // True when an Office document has a rendered PDF, so the client shows it in the
    // pdf.js viewer instead of the download-only iframe fallback.
    bool PdfPreview);

/// <summary>An incoming upload, decoupled from ASP.NET's IFormFile (clean architecture).</summary>
public sealed record FileUpload(Stream Content, string FileName, string? ContentType, long Length);

public sealed record AddLinkResourceRequest(string Url, string Title);

/// <summary>Short-lived playback grant for one resource and one user.</summary>
public sealed record ResourceAccessDto(
    Guid ResourceId,
    LessonResourceType ResourceType,
    string StreamUrl,
    int ExpiresInSeconds);
