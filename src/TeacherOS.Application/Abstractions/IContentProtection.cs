namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Private file storage. Files are written under a root that is NEVER mapped to a
/// public URL; the only way to read them is the token-guarded streaming endpoint.
/// </summary>
public interface IFileStorage
{
    /// <summary>Persists the content under a random name and returns the storage-relative path.</summary>
    Task<string> SaveAsync(string category, string extension, Stream content, CancellationToken ct = default);
    /// <summary>Absolute path for range-enabled streaming responses.</summary>
    string GetPhysicalPath(string storedPath);
    /// <summary>Opens a stored file for reading (e.g. to feed a document converter).</summary>
    Stream OpenRead(string storedPath);
    bool Exists(string storedPath);
    void Delete(string storedPath);
}

/// <summary>
/// Issues and validates short-lived HMAC tokens that authorize streaming exactly one
/// resource for exactly one user. HTML5 media elements cannot send Authorization
/// headers, so playback URLs carry these tokens instead of long-lived credentials —
/// a copied URL dies within minutes and is useless to anyone else.
/// </summary>
public interface IStreamTokenService
{
    string Issue(Guid resourceId, Guid userId, TimeSpan lifetime);

    /// <summary>
    /// Issues a token that expires at exactly <paramref name="expiresUtc"/>. Callers that want
    /// byte-identical tokens across calls (cacheable image URLs) pass a pre-aligned instant;
    /// the lifetime overload reads the clock itself, so two calls never agree to the tick.
    /// </summary>
    string IssueUntil(Guid resourceId, Guid userId, DateTime expiresUtc);

    StreamTokenValidation Validate(string token, Guid resourceId);
}

public sealed record StreamTokenValidation(bool IsValid, Guid? UserId, string? FailureReason);
