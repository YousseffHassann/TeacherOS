using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using A = DocumentFormat.OpenXml.Drawing;
using DocumentType = TeacherOS.Domain.QuestionBank.DocumentType;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Extracts plain text from uploaded documents. Plain text is read as-is; DOCX via the Open XML
/// SDK; digital PDFs are read from their text layer (works with any AI provider); only image-only
/// (scanned) PDFs and images fall through to the vision OCR provider.
/// The rich <see cref="ExtractAsync"/> path additionally keeps embedded figures from digital PDFs
/// and DOCX files, marking each figure's reading position in the text with <c>[IMAGE:n]</c>.
/// </summary>
public sealed class DocumentTextExtractor(IOcrProvider ocr) : IDocumentTextExtractor
{
    /// <summary>Below this many characters a PDF is treated as scanned (no usable text layer).</summary>
    private const int MinPdfTextLength = 40;

    /// <summary>Below this many bytes an embedded image is decoration (bullet, rule, icon), not a figure.</summary>
    private const int MinImageBytes = 2 * 1024;

    /// <summary>Above this many bytes a figure is skipped — the same cap the manual attachment
    /// endpoint enforces, so extraction can't smuggle in files the upload path would reject.</summary>
    private const int MaxImageBytes = 5 * 1024 * 1024;

    /// <summary>Skip decoding PDF rasters whose pixel dimensions imply more than this much
    /// decoded memory (w × h × 4 bytes): a small flate-compressed stream can inflate to a
    /// process-threatening allocation inside TryGetPng, and this check runs before it.</summary>
    private const long MaxDecodeBytes = 64L * 1024 * 1024;

    /// <summary>PDF images narrower or shorter than this many points are skipped as decoration.</summary>
    private const int MinImageDimensionPoints = 50;

    /// <summary>Hard cap on distinct figures kept per document.</summary>
    private const int MaxImagesPerDocument = 20;

    /// <summary>The same image content recurring on this many PDF pages is a logo/watermark — dropped.</summary>
    private const int DecorativePageCount = 3;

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

    public async Task<DocumentExtractionResult> ExtractAsync(Stream content, DocumentType documentType, string fileName, CancellationToken ct = default)
    {
        switch (documentType)
        {
            case DocumentType.Docx:
                using (var buffer = await BufferAsync(content, ct))
                    return ExtractDocxWithImages(buffer);

            case DocumentType.Pdf:
            {
                byte[] bytes;
                using (var buffer = await BufferAsync(content, ct)) bytes = buffer.ToArray();
                // Same scanned-PDF detection as the text-only path: below the threshold the
                // vision OCR transcribes text only — it cannot crop figures out of a scan.
                var embedded = ExtractPdfTextLayer(bytes);
                if (embedded.Length < MinPdfTextLength)
                    return new DocumentExtractionResult(await ocr.ExtractTextAsync(bytes, "application/pdf", ct), []);
                // The image pass parses object streams the text pass never touched (a malformed
                // figure dictionary can throw mid-enumeration). The text layer is already proven
                // good — an image-pass failure degrades to text-only, never to an empty document.
                var rich = ExtractPdfWithImages(bytes);
                return rich.Text.Length > 0 ? rich : new DocumentExtractionResult(embedded, []);
            }

            default:
                // Plain text has no figures; photographed documents go through OCR (text only).
                return new DocumentExtractionResult(await ExtractTextAsync(content, documentType, fileName, ct), []);
        }
    }

    private static string ExtractPdfTextLayer(byte[] bytes)
    {
        try
        {
            using var document = PdfDocument.Open(bytes);
            var builder = new StringBuilder();
            foreach (var page in document.GetPages())
                foreach (var line in BuildLogicalLines(page.GetWords().ToList()))
                    builder.AppendLine(string.Join(" ", line.Select(w => w.DisplayText)));
            return builder.ToString().Trim();
        }
        catch
        {
            // Encrypted/corrupt/image-only PDF — let OCR try instead.
            return string.Empty;
        }
    }

    /// <summary>A PdfPig word placed in correct logical reading order, with its glyph order
    /// un-mirrored for RTL scripts. <see cref="Source"/> keeps the original bounding box (for
    /// figure placement); <see cref="DisplayText"/> is what should actually be emitted.</summary>
    private readonly record struct OrderedWord(Word Source, string DisplayText, bool StartsNewLine);

    /// <summary>Arabic script ranges (incl. supplements and presentation forms). PdfPig has no
    /// bidi support: it hands back glyphs in left-to-right visual/stream order, which for RTL
    /// text is the exact reverse of reading order — both the order of words on a line and, for
    /// any word containing these characters, the order of its own letters.</summary>
    private static bool IsArabic(char c) =>
        c is (>= '؀' and <= 'ۿ')   // Arabic
            or (>= 'ݐ' and <= 'ݿ') // Arabic Supplement
            or (>= 'ࢠ' and <= 'ࣿ') // Arabic Extended-A
            or (>= 'ﭐ' and <= '﷿') // Arabic Presentation Forms-A
            or (>= 'ﹰ' and <= '﻿'); // Arabic Presentation Forms-B

    /// <summary>True for a token that reads left-to-right on its own (digits/Latin, e.g. "30",
    /// "DNA") — these keep their internal order untouched. Everything else (Arabic text, and
    /// standalone punctuation/symbols with no strong direction of their own, e.g. "•") is treated
    /// as part of the surrounding RTL flow — the correct default for an RTL document.</summary>
    private static bool IsLtrToken(string text) =>
        !text.Any(IsArabic) && text.Any(c => char.IsLetterOrDigit(c));

    /// <summary>A word's text with its glyph order reversed back into logical reading order. A
    /// no-op for non-RTL/symbol tokens (reversing one or zero letters changes nothing).</summary>
    private static string LogicalText(Word word) => string.Concat(word.Letters.AsEnumerable().Reverse().Select(l => l.Value));

    /// <summary>Groups a page's words into visual lines (by vertical bounding-box overlap, top to
    /// bottom) and, within each line, reorders them into logical reading order: runs of LTR
    /// tokens (digits/Latin) keep their left-to-right order and position; runs of RTL tokens have
    /// both their word order and each word's own glyph order reversed. This is a pragmatic
    /// approximation of the Unicode Bidi Algorithm sufficient for exam documents — it does not
    /// handle nested embedding levels within a single mixed-script word.</summary>
    private static List<List<OrderedWord>> BuildLogicalLines(IReadOnlyList<Word> words)
    {
        var visualLines = new List<List<Word>>();
        double lineTop = 0, lineBottom = 0;
        foreach (var w in words.OrderByDescending(w => w.BoundingBox.Top))
        {
            if (visualLines.Count > 0 && w.BoundingBox.Bottom < lineTop && w.BoundingBox.Top > lineBottom)
            {
                visualLines[^1].Add(w);
                lineTop = Math.Max(lineTop, w.BoundingBox.Top);
                lineBottom = Math.Min(lineBottom, w.BoundingBox.Bottom);
            }
            else
            {
                visualLines.Add([w]);
                lineTop = w.BoundingBox.Top;
                lineBottom = w.BoundingBox.Bottom;
            }
        }

        var result = new List<List<OrderedWord>>();
        foreach (var line in visualLines)
        {
            line.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));

            var runs = new List<(bool IsLtr, List<Word> Words)>();
            foreach (var word in line)
            {
                var isLtr = IsLtrToken(word.Text);
                if (runs.Count > 0 && runs[^1].IsLtr == isLtr) runs[^1].Words.Add(word);
                else runs.Add((isLtr, [word]));
            }

            // The line's base direction is RTL: runs are read right-to-left, i.e. in the reverse
            // of their left-to-right layout order.
            var ordered = new List<OrderedWord>();
            for (var i = runs.Count - 1; i >= 0; i--)
            {
                var (isLtr, runWords) = runs[i];
                if (isLtr)
                    foreach (var w in runWords) ordered.Add(new OrderedWord(w, w.Text, false));
                else
                    for (var j = runWords.Count - 1; j >= 0; j--)
                        ordered.Add(new OrderedWord(runWords[j], LogicalText(runWords[j]), false));
            }
            if (ordered.Count > 0) ordered[0] = ordered[0] with { StartsNewLine = true };
            result.Add(ordered);
        }
        return result;
    }

    /// <summary>One usable raster found on a PDF page: its content hash (for dedup), bytes, file
    /// extension, and the index of the word it should precede in that page's reading order.</summary>
    private sealed record PdfImageCandidate(string Hash, byte[] Content, string Extension, int InsertIndex);

    private sealed record PdfPageData(List<OrderedWord> Words, List<PdfImageCandidate> Candidates);

    private static DocumentExtractionResult ExtractPdfWithImages(byte[] bytes)
    {
        try
        {
            using var document = PdfDocument.Open(bytes);

            // Pass 1 — per page, collect the words plus every raster that passes the size
            // filters, remembering where each belongs in the reading order: the PDF y-axis
            // points up, so a figure whose top is Y precedes the first word whose baseline
            // sits below it. Marker numbers are only assigned after every page is seen, so
            // decorative repeats (logos/watermarks) can be dropped without leaving gaps.
            var pages = new List<PdfPageData>();
            var pagesByHash = new Dictionary<string, HashSet<int>>();
            foreach (var page in document.GetPages())
            {
                var words = BuildLogicalLines(page.GetWords().ToList()).SelectMany(line => line).ToList();
                var candidates = new List<PdfImageCandidate>();
                foreach (var image in page.GetImages().OrderByDescending(i => i.Bounds.Top))
                {
                    if (image.Bounds.Width < MinImageDimensionPoints || image.Bounds.Height < MinImageDimensionPoints)
                        continue;
                    // Intrinsic pixel dimensions gate the decode BEFORE TryGetPng materializes it.
                    if ((long)image.WidthInSamples * image.HeightInSamples * 4 > MaxDecodeBytes)
                        continue;
                    if (!TryGetImageBytes(image, out var content, out var extension)
                        || content.Length is < MinImageBytes or > MaxImageBytes)
                        continue;

                    var hash = Convert.ToHexString(SHA256.HashData(content));
                    // Words are now in logical reading order (right-to-left per line, top to
                    // bottom), not raw left-to-right layout order — this still finds the word
                    // that should follow the figure when the page is actually read.
                    var insertIndex = words.FindIndex(w => w.Source.BoundingBox.Bottom < image.Bounds.Top);
                    candidates.Add(new PdfImageCandidate(hash, content, extension, insertIndex < 0 ? words.Count : insertIndex));

                    if (!pagesByHash.TryGetValue(hash, out var seenOn)) pagesByHash[hash] = seenOn = [];
                    seenOn.Add(page.Number);
                }
                pages.Add(new PdfPageData(words, candidates));
            }

            var decorative = pagesByHash
                .Where(kv => kv.Value.Count >= DecorativePageCount)
                .Select(kv => kv.Key)
                .ToHashSet();

            // Pass 2 — assign 1-based document-wide markers in reading order and weave the
            // [IMAGE:n] tokens into each page's text. The same content recurring (on fewer
            // than the decorative page count) keeps its first marker: one stored image,
            // several markers in the text.
            var images = new List<ExtractedDocumentImage>();
            var markersByHash = new Dictionary<string, int>();
            var builder = new StringBuilder();
            foreach (var page in pages)
            {
                var markers = new List<(int InsertIndex, int Marker)>();
                foreach (var candidate in page.Candidates)
                {
                    if (decorative.Contains(candidate.Hash)) continue;
                    if (!markersByHash.TryGetValue(candidate.Hash, out var marker))
                    {
                        if (images.Count >= MaxImagesPerDocument) continue;
                        marker = images.Count + 1;
                        markersByHash[candidate.Hash] = marker;
                        images.Add(new ExtractedDocumentImage(marker, candidate.Content, candidate.Extension));
                    }
                    markers.Add((candidate.InsertIndex, marker));
                }

                var pageBuilder = new StringBuilder();
                var line = new StringBuilder();
                for (var i = 0; i <= page.Words.Count; i++)
                {
                    foreach (var (insertIndex, marker) in markers)
                        if (insertIndex == i)
                            AppendToken(line, $"[IMAGE:{marker}]");
                    if (i < page.Words.Count)
                    {
                        var word = page.Words[i];
                        if (word.StartsNewLine && line.Length > 0)
                        {
                            pageBuilder.AppendLine(line.ToString());
                            line.Clear();
                        }
                        AppendToken(line, word.DisplayText);
                    }
                }
                if (line.Length > 0) pageBuilder.AppendLine(line.ToString());
                builder.Append(pageBuilder);
            }

            return new DocumentExtractionResult(builder.ToString().Trim(), images);
        }
        catch
        {
            // Encrypted/corrupt PDF — mirror ExtractPdfTextLayer: empty result, caller decides.
            return new DocumentExtractionResult(string.Empty, []);
        }
    }

    /// <summary>Gets the bytes of a PDF image in a browser-renderable format: the PNG conversion
    /// when PdfPig can produce one, else the raw stream if it already is PNG or JPEG. Other codecs
    /// (CCITT, JBIG2, raw samples) have no usable file form without a rasterizer — skipped.</summary>
    private static bool TryGetImageBytes(IPdfImage image, out byte[] content, out string extension)
    {
        try
        {
            if (image.TryGetPng(out var png) && png is { Length: > 0 })
            {
                content = png;
                extension = ".png";
                return true;
            }

            var raw = image.RawBytes as byte[] ?? image.RawBytes?.ToArray();
            if (raw is { Length: > 3 })
            {
                if (raw[0] == 0x89 && raw[1] == 0x50 && raw[2] == 0x4E && raw[3] == 0x47)
                {
                    content = raw;
                    extension = ".png";
                    return true;
                }
                if (raw[0] == 0xFF && raw[1] == 0xD8 && raw[2] == 0xFF)
                {
                    content = raw;
                    extension = ".jpg";
                    return true;
                }
            }
        }
        catch
        {
            // A single malformed image must not sink the whole parse.
        }

        content = [];
        extension = string.Empty;
        return false;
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

    private static DocumentExtractionResult ExtractDocxWithImages(Stream seekable)
    {
        using var doc = WordprocessingDocument.Open(seekable, isEditable: false);
        var main = doc.MainDocumentPart;
        var body = main?.Document?.Body;
        if (main is null || body is null) return new DocumentExtractionResult(string.Empty, []);

        var images = new List<ExtractedDocumentImage>();
        var markersByHash = new Dictionary<string, int>();
        var lines = new List<string>();
        foreach (var paragraph in body.Descendants<Paragraph>())
        {
            var line = new StringBuilder(paragraph.InnerText);
            // Each a:blip in the paragraph's drawings references an image part by
            // relationship id — resolve it and mark the figure at this paragraph.
            foreach (var blip in paragraph.Descendants<A.Blip>())
            {
                if (blip.Embed?.Value is not { Length: > 0 } relationshipId) continue;

                OpenXmlPart part;
                try { part = main.GetPartById(relationshipId); }
                catch (ArgumentOutOfRangeException) { continue; } // dangling relationship id
                if (part is not ImagePart imagePart) continue;

                var extension = DocxImageExtension(imagePart.ContentType);
                if (extension is null) continue;

                byte[]? content;
                using (var partStream = imagePart.GetStream(FileMode.Open, FileAccess.Read))
                    content = ReadUpTo(partStream, MaxImageBytes);
                // Null means over the cap: the bounded read aborts the zip-entry decompression
                // early instead of inflating an arbitrarily large part into memory first.
                if (content is null || content.Length < MinImageBytes) continue;

                // No page/bounds information in DOCX — dedup by content hash only: the same
                // picture used twice yields one stored image referenced by one marker number.
                var hash = Convert.ToHexString(SHA256.HashData(content));
                if (!markersByHash.TryGetValue(hash, out var marker))
                {
                    if (images.Count >= MaxImagesPerDocument) continue;
                    marker = images.Count + 1;
                    markersByHash[hash] = marker;
                    images.Add(new ExtractedDocumentImage(marker, content, extension));
                }
                AppendToken(line, $"[IMAGE:{marker}]");
            }
            lines.Add(line.ToString());
        }

        return new DocumentExtractionResult(string.Join("\n", lines).Trim(), images);
    }

    /// <summary>Trusted extension for a DOCX image part's declared content type; formats a
    /// browser can't render natively (emf/wmf/tiff…) return null and are skipped.</summary>
    private static string? DocxImageExtension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        _ => null,
    };

    /// <summary>Reads a stream to the end, or returns null as soon as it exceeds
    /// <paramref name="maxBytes"/> — without ever buffering more than the cap.</summary>
    private static byte[]? ReadUpTo(Stream stream, int maxBytes)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static void AppendToken(StringBuilder line, string token)
    {
        if (line.Length > 0) line.Append(' ');
        line.Append(token);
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
