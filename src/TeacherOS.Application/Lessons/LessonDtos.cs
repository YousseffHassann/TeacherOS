using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Lessons;

public sealed record CreateLessonRequest(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished);

public sealed record UpdateLessonRequest(
    Guid? GroupId,
    string Title,
    string? Description,
    string? Summary,
    string? Topic,
    DateTime? LessonDateUtc,
    bool IsPublished);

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
    int ResourceCount);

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
    IReadOnlyList<LessonResourceDto> Resources);

public sealed record LessonResourceDto(
    Guid Id,
    LessonResourceType ResourceType,
    string FileName,
    string? ContentType,
    long? FileSizeBytes,
    string? ExternalUrl,
    int SortOrder);

/// <summary>An incoming upload, decoupled from ASP.NET's IFormFile (clean architecture).</summary>
public sealed record FileUpload(Stream Content, string FileName, string? ContentType, long Length);

public sealed record AddLinkResourceRequest(string Url, string Title);

/// <summary>Short-lived playback grant for one resource and one user.</summary>
public sealed record ResourceAccessDto(
    Guid ResourceId,
    LessonResourceType ResourceType,
    string StreamUrl,
    int ExpiresInSeconds);
