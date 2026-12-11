using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Relays an object-storage file to the player for a provider that cannot sign URLs
/// (TeraBox). Honours a single <c>Range: bytes=N-[M]</c> request with a 206 so the video
/// element can seek; anything else gets the whole file. The bytes are copied as they arrive,
/// never buffered.
/// </summary>
public sealed class ObjectRangeResult(string key, string contentType) : IActionResult
{
    public async Task ExecuteResultAsync(ActionContext context)
    {
        var http = context.HttpContext;
        var response = http.Response;
        var storage = http.RequestServices.GetRequiredService<IObjectStorage>();
        var (start, end) = ParseRange(http.Request.Headers.Range.ToString());

        await using var range = await storage.OpenRangeAsync(key, start, end, http.RequestAborted);

        response.Headers.AcceptRanges = "bytes";
        if (start is not null && range.Start > range.End)
        {
            response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            response.Headers.ContentRange = $"bytes */{range.TotalLength}";
            return;
        }

        response.StatusCode = start is null ? StatusCodes.Status200OK : StatusCodes.Status206PartialContent;
        if (start is not null)
            response.Headers.ContentRange = $"bytes {range.Start}-{range.End}/{range.TotalLength}";
        response.ContentType = contentType;
        response.ContentLength = range.Length;
        await range.Content.CopyToAsync(response.Body, 81920, http.RequestAborted);
    }

    /// <summary>One "bytes=N-" or "bytes=N-M" range, else (null, null) = the whole file.
    /// Suffix ranges ("bytes=-500") and multipart ranges are answered with the whole file,
    /// which the HTTP spec allows.</summary>
    public static (long? Start, long? End) ParseRange(string? header)
    {
        if (!RangeHeaderValue.TryParse(header, out var parsed)
            || !parsed.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)
            || parsed.Ranges.Count != 1)
            return (null, null);
        var range = parsed.Ranges.Single();
        return range.From is { } from && (range.To is null || range.To >= from)
            ? (from, range.To)
            : (null, null);
    }
}
