namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Converts office documents (Word/PowerPoint) to PDF so they can be shown in the same
/// protected pdf.js viewer as native PDFs — browsers cannot render .docx/.pptx inline.
/// Implementations must be resilient: a missing converter or a bad file returns null
/// rather than throwing, so an upload still succeeds with the original file stored.
/// </summary>
public interface IDocumentPdfConverter
{
    /// <summary>True if this file extension (e.g. ".docx") is convertible to PDF.</summary>
    bool CanConvert(string extension);

    /// <summary>
    /// Converts the source document to PDF. Returns a readable stream positioned at the
    /// start, or <c>null</c> when conversion is disabled, the tool is unavailable, or it
    /// fails/ times out. The caller owns and must dispose the returned stream.
    /// </summary>
    Task<Stream?> ConvertToPdfAsync(Stream source, string extension, CancellationToken ct = default);
}
