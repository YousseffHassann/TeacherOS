using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Infrastructure.Documents;
using Xunit;
using A = DocumentFormat.OpenXml.Drawing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
using Wp = DocumentFormat.OpenXml.Drawing.Wordprocessing;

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

    // --- Rich extraction (text + figures) ---

    [Fact]
    public async Task ExtractAsync_Docx_EmbeddedImage_MarksItsParagraph_AndBytesRoundTrip()
    {
        var png = FakePng(3000);
        var docx = BuildDocx(("First question text", null), ("Look at the figure:", png), ("Last paragraph", null));
        using var stream = new MemoryStream(docx);

        var result = await Extractor.ExtractAsync(stream, DocumentType.Docx, "exam.docx");

        var lines = result.Text.Split('\n');
        Assert.Equal("First question text", lines[0]);
        Assert.Equal("Look at the figure: [IMAGE:1]", lines[1]); // marker lands in ITS paragraph
        Assert.Equal("Last paragraph", lines[2]);

        var image = Assert.Single(result.Images);
        Assert.Equal(1, image.Marker);
        Assert.Equal(".png", image.Extension);
        Assert.Equal(png, image.Content); // bytes round-trip untouched
    }

    [Fact]
    public async Task ExtractAsync_Docx_TinyImage_IsFilteredOutAsDecoration()
    {
        var docx = BuildDocx(("Question with a small icon", FakePng(1024))); // under the 2 KB floor
        using var stream = new MemoryStream(docx);

        var result = await Extractor.ExtractAsync(stream, DocumentType.Docx, "exam.docx");

        Assert.DoesNotContain("[IMAGE:", result.Text);
        Assert.Empty(result.Images);
    }

    [Fact]
    public async Task ExtractAsync_Docx_SameImageTwice_KeepsOneImageWithOneMarkerNumber()
    {
        var png = FakePng(2500);
        var docx = BuildDocx(("Question one", png), ("Question two", png));
        using var stream = new MemoryStream(docx);

        var result = await Extractor.ExtractAsync(stream, DocumentType.Docx, "exam.docx");

        // Identical bytes dedupe by hash: one stored image, the same marker in both paragraphs.
        var lines = result.Text.Split('\n');
        Assert.Equal("Question one [IMAGE:1]", lines[0]);
        Assert.Equal("Question two [IMAGE:1]", lines[1]);
        Assert.Equal(1, Assert.Single(result.Images).Marker);
    }

    [Fact]
    public async Task ExtractTextAsync_Docx_StaysMarkerFree_ForKnowledgeImport()
    {
        var docx = BuildDocx(("Notes paragraph", FakePng(3000)));
        using var stream = new MemoryStream(docx);

        var text = await Extractor.ExtractTextAsync(stream, DocumentType.Docx, "notes.docx");

        Assert.Equal("Notes paragraph", text); // the RAG import path sees no [IMAGE:n] noise
    }

    [Fact]
    public async Task ExtractAsync_TextAndOcrPaths_CarryNoImages()
    {
        using (var text = new MemoryStream(Encoding.UTF8.GetBytes("plain questions")))
        {
            var result = await Extractor.ExtractAsync(text, DocumentType.Text, "exam.txt");
            Assert.Equal("plain questions", result.Text);
            Assert.Empty(result.Images);
        }

        using (var image = new MemoryStream([0x89, 0x50, 0x4E, 0x47]))
        {
            // Vision OCR transcribes text only — it cannot crop figures out of a photo.
            var result = await Extractor.ExtractAsync(image, DocumentType.Image, "scan.png");
            Assert.Equal(MarkerOcrProvider.Marker, result.Text);
            Assert.Empty(result.Images);
        }
    }

    [Fact]
    public async Task DigitalPdf_ArabicRtlText_ReadsInLogicalOrder_NotMirrored()
    {
        // PdfPig hands back RTL glyphs in left-to-right visual/stream order — the exact reverse
        // of reading order. Without bidi-aware reordering "اختبار مادة الأحياء" (title) comes out
        // as "ءايحلأا ةدام رابتخا": both word order and each word's own letters mirrored.
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "arabic-exam.pdf"));
        using var stream = new MemoryStream(bytes);

        var text = await Extractor.ExtractTextAsync(stream, DocumentType.Pdf, "arabic-exam.pdf");

        Assert.DoesNotContain(MarkerOcrProvider.Marker, text); // did NOT fall back to OCR
        Assert.Contains("اختبار مادة الأحياء", text); // title: word order AND letter order both correct
        Assert.Contains("الصف الثالث الثانوي", text); // multi-word RTL run stays in reading order
        Assert.Contains("الزمن: 30 دقيقة", text); // digits embedded in RTL text keep their own left-to-right order
        Assert.Contains("أ التفرعات الشجيرية ب غلاف الميالين", text); // MCQ choice line, readable end to end

        // The mirrored forms must not survive anywhere in the output.
        Assert.DoesNotContain("ءايحلأا", text);
        Assert.DoesNotContain("موسومورك", text);
    }

    private static async Task<string> ReadPdfAsync(string name)
    {
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", name)));
        return (await Extractor.ExtractAsync(stream, DocumentType.Pdf, name)).Text;
    }

    [Fact]
    public async Task DigitalPdf_EnglishLineWithSymbols_IsNotReversed()
    {
        // Stand-alone symbols used to be read right to left everywhere: "? 7 = x + 1. What is … 2".
        var text = await ReadPdfAsync("symbols-exam.pdf");

        Assert.Contains("1. What is the value of x if 2 + x = 7 ?", text);
        Assert.Contains("2. Force = mass x acceleration - true or false?", text);
        Assert.Contains("3. The SI unit of force is the ________ .", text); // the blank stays on its line
    }

    [Fact]
    public async Task DigitalPdf_ShapedArabicGlyphs_BecomePlainLetters_WithBracketsTheRightWayRound()
    {
        var text = await ReadPdfAsync("arabic-shaped-exam.pdf");

        Assert.Contains("اختر الإجابة الصحيحة", text);
        Assert.Contains("ضع علامة (✓) أو (✗)", text);
        Assert.DoesNotContain(text, c => c is >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC');
    }

    [Theory]
    [InlineData("arabic-exam.pdf", 10, 10)]       // has an answer key
    [InlineData("arabic-shaped-exam.pdf", 5, 0)]  // has none
    [InlineData("symbols-exam.pdf", 3, 3)]
    public async Task DigitalPdf_IsReadIntoQuestions_WithoutAnyAi(string name, int expected, int answered)
    {
        var questions = TeacherOS.Application.QuestionBank.RuleBasedQuestionParser.Parse(await ReadPdfAsync(name));

        Assert.Equal(expected, questions.Count);
        Assert.Equal(answered, questions.Count(q => q.CorrectAnswer is not null || q.Choices.Count(c => c.IsCorrect) == 1));
    }

    [Fact]
    public async Task ExtractAsync_Docx_KeepsListNumbers_Breaks_Powers_AndHighlightedAnswer()
    {
        // Numbers and option letters typed with Word's list buttons are not in the paragraph text.
        static W.Paragraph Item(int level, params W.Run[] runs)
        {
            var paragraph = new W.Paragraph(new W.ParagraphProperties(new W.NumberingProperties(
                new W.NumberingLevelReference { Val = level }, new W.NumberingId { Val = 1 })));
            paragraph.Append(runs);
            return paragraph;
        }
        static W.Run Run(string text) => new(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });
        static W.Level Level(int index, W.NumberFormatValues format, string text) => new(
            new W.StartNumberingValue { Val = 1 }, new W.NumberingFormat { Val = format }, new W.LevelText { Val = text }) { LevelIndex = index };

        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.AddNewPart<NumberingDefinitionsPart>().Numbering = new W.Numbering(
                new W.AbstractNum(Level(0, W.NumberFormatValues.Decimal, "%1."), Level(1, W.NumberFormatValues.ArabicAbjad, "%2)")) { AbstractNumberId = 0 },
                new W.NumberingInstance(new W.AbstractNumId { Val = 0 }) { NumberID = 1 });

            var power = Run("2");
            power.RunProperties = new W.RunProperties(new W.VerticalTextAlignment { Val = W.VerticalPositionValues.Superscript });
            var answer = Run("9");
            answer.RunProperties = new W.RunProperties(new W.Highlight { Val = W.HighlightColorValues.Yellow });
            main.Document = new W.Document(new W.Body(
                Item(0, Run("ناتج 3"), power, Run(" يساوي")),
                Item(1, Run("6")), Item(1, answer), Item(1, Run("12")),
                Item(0, Run("Pick one"), new W.Run(new W.Break()), Run("a) x"), new W.Run(new W.TabChar()), Run("b) y")),
                Item(1, Run("restarts"))));
            main.Document.Save();
        }

        stream.Position = 0;
        var text = (await Extractor.ExtractAsync(stream, DocumentType.Docx, "exam.docx")).Text;

        Assert.Equal("1. ناتج 3² يساوي\nأ) 6\nب) 9 ✓\nج) 12\n2. Pick one\na) x\tb) y\nأ) restarts", text);

        // The knowledge import wants the prose, not the answer marks.
        stream.Position = 0;
        Assert.DoesNotContain("✓", await Extractor.ExtractTextAsync(stream, DocumentType.Docx, "exam.docx"));
    }

    [Fact]
    public async Task ExtractAsync_DigitalPdfWithoutFigures_MatchesTextOnlyPath()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-exam.pdf"));
        using var stream = new MemoryStream(bytes);

        var result = await Extractor.ExtractAsync(stream, DocumentType.Pdf, "sample-exam.pdf");

        Assert.Contains("polymorphism", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[IMAGE:", result.Text);
        Assert.Empty(result.Images);
    }

    /// <summary>PNG signature followed by deterministic filler, sized to order.</summary>
    private static byte[] FakePng(int totalLength, byte seed = 0)
    {
        var bytes = new byte[totalLength];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        for (var i = 8; i < bytes.Length; i++) bytes[i] = (byte)((i + seed) % 251);
        return bytes;
    }

    /// <summary>Builds an in-memory .docx: one paragraph per entry, optionally embedding an
    /// image part referenced by an a:blip drawing inside that paragraph.</summary>
    private static byte[] BuildDocx(params (string Text, byte[]? ImageBytes)[] paragraphs)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new W.Body();
            foreach (var (text, imageBytes) in paragraphs)
            {
                var paragraph = new W.Paragraph(new W.Run(new W.Text(text)));
                if (imageBytes is not null)
                {
                    var part = main.AddImagePart("image/png");
                    using (var image = new MemoryStream(imageBytes)) part.FeedData(image);
                    // The wp:inline wrapper matters: without it the reopened SDK tree treats
                    // the drawing's children as unknown elements and Descendants<Blip> is empty.
                    paragraph.Append(new W.Run(new W.Drawing(
                        new Wp.Inline(new A.Graphic(new A.GraphicData(
                            new Pic.Picture(new Pic.BlipFill(new A.Blip { Embed = main.GetIdOfPart(part) }))))))));
                }
                body.Append(paragraph);
            }
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return stream.ToArray();
    }
}
