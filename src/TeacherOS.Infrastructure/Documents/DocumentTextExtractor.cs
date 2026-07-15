using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using UglyToad.PdfPig;
using DocumentType = TeacherOS.Domain.QuestionBank.DocumentType;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Extracts plain text from uploaded documents. Plain text is read as-is; DOCX via the Open XML
/// SDK; digital PDFs are read from their text layer (works with any AI provider); only image-only
/// (scanned) PDFs and images fall through to the vision OCR provider.
/// </summary>
public sealed class DocumentTextExtractor(IOcrProvider ocr) : IDocumentTextExtractor
{
    /// <summary>Below this many characters a PDF is treated as scanned (no usable text layer).</summary>
    private const int MinPdfTextLength = 40;

    public async Task<string> ExtractTextAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default)
    {
        switch (documentType)
        {
            case DocumentType.Text:
                using (var reader = new StreamReader(content, leaveOpen: true))
                    return await reader.ReadToEndAsync(ct);

            case DocumentType.Docx:
                return ExtractDocx(await BufferAsync(content, ct));

            case DocumentType.Pdf:
            {
                byte[] bytes;
                using (var buffer = await BufferAsync(content, ct)) bytes = buffer.ToArray();
                // A digital PDF carries an extractable text layer — use it (no vision model
                // needed). Only genuinely scanned PDFs fall through to OCR.
                var embedded = ExtractPdfTextLayer(bytes);
                return embedded.Length >= MinPdfTextLength
                    ? embedded
                    : await ocr.ExtractTextAsync(bytes, "application/pdf", ct);
            }

            case DocumentType.Image:
                using (var buffer = await BufferAsync(content, ct))
                    return await ocr.ExtractTextAsync(buffer.ToArray(), MediaType(fileName), ct);

            default:
                throw new NotSupportedException($"Unsupported document type: {documentType}.");
        }
    }

    private static string ExtractPdfTextLayer(byte[] bytes)
    {
        try
        {
            using var document = PdfDocument.Open(bytes);
            var builder = new StringBuilder();
            foreach (var page in document.GetPages())
                builder.AppendLine(string.Join(" ", page.GetWords().Select(w => w.Text)));
            return builder.ToString().Trim();
        }
        catch
        {
            // Encrypted/corrupt/image-only PDF — let OCR try instead.
            return string.Empty;
        }
    }

    private static string MediaType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "application/octet-stream",
    };

    private static string ExtractDocx(Stream seekable)
    {
        using var doc = WordprocessingDocument.Open(seekable, isEditable: false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return string.Empty;

        // Paragraph-per-line preserves question boundaries far better than Body.InnerText,
        // which concatenates every run with no separators.
        var lines = body.Descendants<Paragraph>().Select(p => p.InnerText);
        return string.Join("\n", lines).Trim();
    }

    private static async Task<MemoryStream> BufferAsync(Stream content, CancellationToken ct)
    {
        // The Open XML SDK needs a seekable stream; uploaded/storage streams may not be.
        var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        return buffer;
    }
}
