using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Abstractions;

/// <summary>Extracts plain text from an uploaded source document, ready for AI extraction:
/// text/DOCX are read directly, scanned PDFs/images are transcribed via OCR. The file name
/// supplies the media type for the OCR call.</summary>
public interface IDocumentTextExtractor
{
    Task<string> ExtractTextAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default);
}
