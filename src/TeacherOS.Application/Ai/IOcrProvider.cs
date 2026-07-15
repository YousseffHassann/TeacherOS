namespace TeacherOS.Application.Ai;

/// <summary>
/// Transcribes text from a scanned image or PDF using a vision-capable model. Separate seam
/// from <see cref="IAiCompletionProvider"/> because the input is binary, not text; the
/// transcribed output then flows through the normal question-extraction pipeline.
/// </summary>
public interface IOcrProvider
{
    Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default);
}
