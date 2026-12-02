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
    /// <summary>
    /// Staff can lock the discussion: while closed, students can read the thread and react
    /// but cannot post comments or replies. Staff keep posting so they can leave a closing note.
    /// </summary>
    public bool CommentsClosed { get; set; }
    /// <summary>
    /// Optional cover image for the student's lesson cards and page header. A private-storage
    /// path (random name), never a public URL: the SPA gets a short-lived signed URL per user,
    /// like every other stored image. Null = the portal draws a generated cover instead.
    /// </summary>
    public string? PosterStoragePath { get; set; }
    /// <summary>Trusted content type of <see cref="PosterStoragePath"/>, derived from the
    /// validated extension at upload — never the client's header.</summary>
    public string? PosterContentType { get; set; }
    /// <summary>Whether the lesson is sold on its own, as a course of its own (see <see cref="LessonEnrollment"/>).</summary>
    public LessonAccessMode AccessMode { get; set; } = LessonAccessMode.Groups;
    /// <summary>The price of enrolling in this lesson alone; set whenever it is sold.</summary>
    public decimal? Price { get; set; }
    /// <summary>What an online-only student (<see cref="Students.Student.IsOnlineOnly"/>) pays instead
    /// of <see cref="Price"/>; null means the same price for everyone.</summary>
    public decimal? OnlinePrice { get; set; }
    /// <summary>How long one purchase opens the lesson; null means for good.</summary>
    public int? AccessDays { get; set; }
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public Group? Group { get; set; }
    public ICollection<LessonResource> Resources { get; set; } = new List<LessonResource>();
    /// <summary>Dates on which this same material is delivered to individual groups.</summary>
    public ICollection<LessonSession> Sessions { get; set; } = new List<LessonSession>();
}

/// <summary>A delivery of a lesson to one group. The lesson owns the shared material.</summary>
public class LessonSession : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid LessonId { get; set; }
    public Guid GroupId { get; set; }
    public DateTime? SessionDateUtc { get; set; }

    public Lesson? Lesson { get; set; }
    public Group? Group { get; set; }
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
    /// <summary>
    /// Videos only: how many viewing sittings each student gets. Null = unlimited.
    /// Teachers can reset a student's used views when the budget runs out.
    /// </summary>
    public int? MaxViews { get; set; }
    /// <summary>
    /// Videos only: the video's id at the streaming provider (a saved live-lesson recording).
    /// Such a video has no <see cref="StoredPath"/> — the playback grant hands out a signed
    /// provider URL instead of the local stream endpoint. Null for uploaded files.
    /// </summary>
    public string? StreamVideoId { get; set; }
    /// <summary>
    /// Videos only: the file's key in the private object-storage bucket (Cloudflare R2). Such
    /// a video has no <see cref="StoredPath"/> — the stream endpoint redirects to a signed,
    /// expiring bucket URL instead of reading local disk. Null for files kept on disk.
    /// </summary>
    public string? ObjectStorageKey { get; set; }

    public Lesson? Lesson { get; set; }
}
