using TeacherOS.Domain.Academics;

namespace TeacherOS.Application.Academics;

// --- Subjects ---

public sealed record SubjectDto(Guid Id, string Name, string? Description);

public sealed record CreateSubjectRequest(string Name, string? Description);

// --- Courses ---

public sealed record CourseDto(
    Guid Id,
    Guid SubjectId,
    string SubjectName,
    string Title,
    string? Description,
    string? GradeLevel,
    bool IsActive,
    int GroupCount);

public sealed record CreateCourseRequest(
    Guid SubjectId,
    string Title,
    string? Description,
    string? GradeLevel);

public sealed record UpdateCourseRequest(
    Guid SubjectId,
    string Title,
    string? Description,
    string? GradeLevel,
    bool IsActive);

// --- Groups ---

public sealed record GroupDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    string Name,
    int? Capacity,
    string? ScheduleSummary,
    bool IsActive,
    int ActiveStudentCount);

public sealed record CreateGroupRequest(
    Guid CourseId,
    string Name,
    int? Capacity,
    string? ScheduleSummary);

public sealed record UpdateGroupRequest(
    string Name,
    int? Capacity,
    string? ScheduleSummary,
    bool IsActive);

// --- Enrollment ---

public sealed record EnrollStudentsRequest(IReadOnlyList<Guid> StudentIds);

/// <summary>Bulk enrollment outcome: duplicates are skipped, not errors.</summary>
public sealed record EnrollStudentsResult(int EnrolledCount, int SkippedCount);

public sealed record GroupStudentDto(
    Guid StudentId,
    string FullName,
    string? FullNameAr,
    string? GradeLevel,
    GroupStudentStatus Status,
    DateTime EnrolledAtUtc);
