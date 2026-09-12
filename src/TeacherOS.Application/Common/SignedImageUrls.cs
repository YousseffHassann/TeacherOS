using System.Security.Cryptography;
using System.Text;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Application.Common;

/// <summary>
/// Builds the URLs the SPA puts in plain <c>&lt;img&gt;</c> tags for private images (lesson
/// posters, the center logo). Image elements cannot send the JWT, so — exactly like lesson
/// streams and exam figures — the URL carries an HMAC token bound to the image's owner id and
/// the current user. Two twists for images that render dozens of times per page: the token
/// expiry is aligned to the day boundary, so every URL issued during one day is byte-identical
/// and the browser cache actually hits; and a version tag derived from the stored path is
/// appended, so replacing the file changes the URL and nobody keeps seeing a stale poster.
/// </summary>
public interface ISignedImageUrls
{
    /// <summary>Signed poster URL, or null when the lesson has no poster.</summary>
    string? LessonPoster(Guid lessonId, string? storedPath);

    /// <summary>Signed logo URL, or null when the center has no logo.</summary>
    string? CenterLogo(Guid tenantId, string? storedPath);
}

public sealed class SignedImageUrls(IStreamTokenService tokens, ICurrentUser currentUser, IClock clock) : ISignedImageUrls
{
    /// <summary>Seconds a served image may sit in the browser cache: one day, the shortest
    /// life a day-aligned token can have, so a cached image never outlives its URL.</summary>
    public const int CacheSeconds = 24 * 60 * 60;

    public string? LessonPoster(Guid lessonId, string? storedPath) =>
        storedPath is null ? null : Build($"/api/v1/lessons/{lessonId}/poster", lessonId, storedPath);

    public string? CenterLogo(Guid tenantId, string? storedPath) =>
        storedPath is null ? null : Build($"/api/v1/portal/branding/{tenantId}/logo", tenantId, storedPath);

    /// <summary>The one instant every token issued on a given UTC day expires at: the day after
    /// tomorrow at 00:00, i.e. between 24 and 48 hours away. Passed as an absolute time so the
    /// token service cannot re-read the clock and drift by a tick between two calls.</summary>
    public static DateTime ExpiryFrom(DateTime utcNow) => utcNow.Date.AddDays(2);

    private string Build(string path, Guid ownerId, string storedPath)
    {
        var token = tokens.IssueUntil(ownerId, currentUser.UserId ?? Guid.Empty, ExpiryFrom(clock.UtcNow));
        return $"{path}?token={Uri.EscapeDataString(token)}&v={Version(storedPath)}";
    }

    /// <summary>Short, stable tag of the stored path (a random name that changes with every
    /// replacement): enough to bust the cache without exposing the path itself.</summary>
    private static string Version(string storedPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(storedPath));
        return Convert.ToHexStringLower(hash.AsSpan(0, 6));
    }
}
