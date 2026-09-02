using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Abstractions;

/// <summary>A figure pulled out of a source document. <see cref="Marker"/> is the 1-based,
/// document-wide number of the <c>[IMAGE:n]</c> marker inserted into the extracted text at the
/// figure's reading position, so the AI extraction stage can tie figures back to questions.</summary>
public sealed record ExtractedDocumentImage(int Marker, byte[] Content, string Extension);

/// <summary>Extracted document text plus any embedded figures worth keeping. The text carries
/// an <c>[IMAGE:n]</c> marker wherever a kept figure appeared.</summary>
public sealed record DocumentExtractionResult(string Text, IReadOnlyList<ExtractedDocumentImage> Images);

/// <summary>Extracts plain text from an uploaded source document, ready for AI extraction:
/// text/DOCX are read directly, scanned PDFs/images are transcribed via OCR. The file name
/// supplies the media type for the OCR call.</summary>
public interface IDocumentTextExtractor
{
    Task<string> ExtractTextAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default);

    /// <summary>Extracts text AND any embedded figures, leaving an <c>[IMAGE:n]</c> marker in the
    /// text at each figure's reading position. Default implementation returns text only, so
    /// text-only extractors (and existing fakes) keep working unchanged.</summary>
    async Task<DocumentExtractionResult> ExtractAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default) =>
        new(await ExtractTextAsync(content, documentType, fileName, ct), []);
}
