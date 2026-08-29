using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Lessons;

public class Lesson : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Null means the lesson is visible to every group of the course.</summary>
    public Guid? GroupId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public string? Summary { get; set; }
    public string? Topic { get; set; }
    public DateTime? LessonDateUtc { get; set; }
    public bool IsPublished { get; set; }
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public Group? Group { get; set; }
    public ICollection<LessonResource> Resources { get; set; } = new List<LessonResource>();
}

public enum LessonResourceType
{
    Video = 1,
    Pdf = 2,
    Document = 3,
    Image = 4,
    Link = 5,
    Other = 6
}

/// <summary>
/// A protected lesson file. Files live outside any publicly served directory and are
/// only reachable through the streaming endpoint, which requires a short-lived signed
/// token bound to the requesting user — there is no direct or permanent URL to steal.
/// </summary>
public class LessonResource : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    public LessonResourceType ResourceType { get; set; }
    /// <summary>Original upload name, shown in the UI.</summary>
    public required string FileName { get; set; }
    /// <summary>Random storage-relative path; never derived from user input.</summary>
    public string? StoredPath { get; set; }
    /// <summary>
    /// For Office documents: storage-relative path of the PDF rendered from the original
    /// (via LibreOffice) so it can be shown in the protected pdf.js viewer. Null when the
    /// resource is not an Office document or conversion was unavailable/failed.
    /// </summary>
    public string? PdfStoredPath { get; set; }
    public string? ContentType { get; set; }
    public long? FileSizeBytes { get; set; }
    /// <summary>For <see cref="LessonResourceType.Link"/> resources (e.g. YouTube).</summary>
    public string? ExternalUrl { get; set; }
    public int SortOrder { get; set; }

    public Lesson? Lesson { get; set; }
}
    /// For Office documents: storage-relative path of the PDF rendered from the original
    /// (via LibreOffice) so it can be shown in the protected pdf.js viewer. Null when the
    /// resource is not an Office document or conversion was unavailable/failed.
    /// </summary>
    public string? PdfStoredPath { get; set; }
    public string? ContentType { get; set; }
    public long? FileSizeBytes { get; set; }
    /// <summary>For <see cref="LessonResourceType.Link"/> resources (e.g. YouTube).</summary>
    public string? ExternalUrl { get; set; }
    public int SortOrder { get; set; }

    public Lesson? Lesson { get; set; }
}
