using System.Text;
using TeacherOS.Application.Ai;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Ai;
using TeacherOS.Infrastructure.Documents;
using Xunit;

namespace TeacherOS.UnitTests;

public class DocumentTextExtractorTests
{
    /// <summary>OCR sentinel so a test can tell the text-layer path from the OCR fallback.</summary>
    private sealed class MarkerOcrProvider : IOcrProvider
    {
        public const string Marker = "<<OCR-FALLBACK>>";
        public Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default) =>
            Task.FromResult(Marker);
    }

    private static readonly DocumentTextExtractor Extractor = new(new MarkerOcrProvider());

    [Fact]
    public async Task DigitalPdf_ReadsTextLayer_WithoutOcr()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-exam.pdf"));
        using var stream = new MemoryStream(bytes);

        var text = await Extractor.ExtractTextAsync(stream, DocumentType.Pdf, "sample-exam.pdf");

        Assert.DoesNotContain(MarkerOcrProvider.Marker, text); // did NOT fall back to OCR
        Assert.Contains("polymorphism", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("encapsulation", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ScannedPdf_WithNoTextLayer_FallsBackToOcr()
    {
        // Not a real PDF text layer → extraction yields nothing → OCR path is taken.
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 not-really-a-pdf"));

        var text = await Extractor.ExtractTextAsync(stream, DocumentType.Pdf, "scan.pdf");

        Assert.Equal(MarkerOcrProvider.Marker, text);
    }

    [Fact]
    public async Task Image_AlwaysUsesOcr()
    {
        using var stream = new MemoryStream([0x89, 0x50, 0x4E, 0x47]); // PNG magic bytes

        var text = await Extractor.ExtractTextAsync(stream, DocumentType.Image, "scan.png");

        Assert.Equal(MarkerOcrProvider.Marker, text);
    }
}
