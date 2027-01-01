using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using TeacherOS.Application.Abstractions;
using A = DocumentFormat.OpenXml.Drawing;
using M = DocumentFormat.OpenXml.Math;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Reads a Word document as one text line per paragraph, keeping what InnerText silently drops and
/// an exam depends on: automatic list numbers ("1." / "أ)"), tabs and line breaks between options,
/// superscripts and equations, and (for question extraction) the figure and highlighted-answer marks.
/// </summary>
internal static class DocxTextReader
{
    /// <summary>Appended after highlighted text: teachers commonly highlight the right option.</summary>
    private const string CorrectMark = "✓";

    /// <param name="stream">Seekable .docx content.</param>
    /// <param name="forQuestions">Adds <c>[IMAGE:n]</c> figure markers and ✓ highlight marks; off for
    /// the knowledge import, which wants plain prose.</param>
    /// <param name="minImageBytes">Smaller images are decoration.</param>
    /// <param name="maxImageBytes">Larger images are skipped.</param>
    /// <param name="maxImages">Cap on distinct figures kept.</param>
    public static DocumentExtractionResult Read(
        Stream stream, bool forQuestions, int minImageBytes, int maxImageBytes, int maxImages)
    {
        using var doc = WordprocessingDocument.Open(stream, isEditable: false);
        var main = doc.MainDocumentPart;
        var body = main?.Document?.Body;
        if (main is null || body is null) return new DocumentExtractionResult(string.Empty, []);

        var numbering = new Numbering(main);
        var images = new List<ExtractedDocumentImage>();
        var markersByHash = new Dictionary<string, int>();
        var lines = new List<string>();

        foreach (var paragraph in body.Descendants<Paragraph>())
        {
            // Word stores a text box twice (modern + legacy fallback); read it once.
            if (paragraph.Ancestors<AlternateContentFallback>().Any()) continue;

            var content = new StringBuilder();
            var highlighted = false;
            foreach (var child in paragraph.ChildElements) Render(child, content, forQuestions, ref highlighted);
            if (highlighted) CloseHighlight(content);

            var line = new StringBuilder(content.ToString().Trim(' '));
            // An empty list paragraph shows no number in Word's own flow either way that matters
            // here, and counting it would shift every later question number.
            if (line.Length > 0 && numbering.Next(paragraph) is { Length: > 0 } label)
                line.Insert(0, label + " ");

            if (forQuestions)
                foreach (var blip in paragraph.Descendants<A.Blip>())
                {
                    if (blip.Ancestors<Paragraph>().First() != paragraph
                        || blip.Ancestors<AlternateContentFallback>().Any()) continue;
                    if (MarkerFor(main, blip, images, markersByHash, minImageBytes, maxImageBytes, maxImages) is { } marker)
                    {
                        if (line.Length > 0) line.Append(' ');
                        line.Append("[IMAGE:").Append(marker).Append(']');
                    }
                }
            lines.Add(line.ToString());
        }

        return new DocumentExtractionResult(string.Join("\n", lines).Trim(), images);
    }

    private static void Render(OpenXmlElement element, StringBuilder output, bool markHighlights, ref bool highlighted)
    {
        switch (element)
        {
            case Paragraph:                 // text-box paragraph: emitted as its own line
            case AlternateContentFallback:
            case DeletedRun:
            case ParagraphProperties:
            case RunProperties:
            case FieldCode:                 // field instructions ("PAGE \* MERGEFORMAT"), not text
                return;

            case Run run:
            {
                var isHighlighted = markHighlights
                    && run.RunProperties?.Highlight?.Val is { } color && color != HighlightColorValues.None;
                if (highlighted && !isHighlighted && !string.IsNullOrWhiteSpace(run.InnerText)) CloseHighlight(output);
                highlighted = isHighlighted || (highlighted && string.IsNullOrWhiteSpace(run.InnerText));

                var start = output.Length;
                foreach (var child in run.ChildElements) Render(child, output, markHighlights, ref highlighted);
                ApplyVerticalAlignment(run.RunProperties?.VerticalTextAlignment?.Val, output, start);
                return;
            }

            case Text text: output.Append(text.Text); return;
            case TabChar: output.Append('\t'); return;
            case Break or CarriageReturn: output.Append('\n'); return;
            case NoBreakHyphen: output.Append('-'); return;
            case SymbolChar symbol: output.Append(Symbol(symbol)); return;

            case M.Text mathText: output.Append(mathText.Text); return;
            case M.Fraction fraction:
                output.Append(Group(fraction.Numerator)).Append('/').Append(Group(fraction.Denominator));
                return;
            case M.Superscript power:
                output.Append(Plain(power.Base)).Append(Raise(Plain(power.SuperArgument)));
                return;
            case M.Subscript sub:
                output.Append(Plain(sub.Base)).Append(Lower(Plain(sub.SubArgument)));
                return;
            case M.SubSuperscript both:
                output.Append(Plain(both.Base)).Append(Lower(Plain(both.SubArgument))).Append(Raise(Plain(both.SuperArgument)));
                return;
            case M.Radical radical:
                output.Append(Plain(radical.Degree) is { Length: > 0 } degree ? Raise(degree) : string.Empty)
                    .Append('√').Append(Group(radical.Base));
                return;
            case M.Delimiter delimiter:
                output.Append(delimiter.DelimiterProperties?.BeginChar?.Val?.Value ?? "(");
                output.Append(string.Join(", ", delimiter.Elements<M.Base>().Select(Plain)));
                output.Append(delimiter.DelimiterProperties?.EndChar?.Val?.Value ?? ")");
                return;

            default:
                foreach (var child in element.ChildElements) Render(child, output, markHighlights, ref highlighted);
                return;
        }
    }

    private static void CloseHighlight(StringBuilder output)
    {
        var end = output.Length;
        while (end > 0 && char.IsWhiteSpace(output[end - 1])) end--;
        output.Insert(end, " " + CorrectMark);
    }

    private static string Plain(OpenXmlElement? element)
    {
        if (element is null) return string.Empty;
        var output = new StringBuilder();
        var highlighted = false;
        foreach (var child in element.ChildElements) Render(child, output, false, ref highlighted);
        return output.ToString().Trim();
    }

    private static string Group(OpenXmlElement? element)
    {
        var text = Plain(element);
        return text.Length <= 1 || text.All(char.IsLetterOrDigit) ? text : $"({text})";
    }

    private const string Raisable = "0123456789+-=()n";
    private const string Raised = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿ";
    private const string Lowerable = "0123456789+-=()";
    private const string Lowered = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎";

    private static string Raise(string text) => Shift(text, Raisable, Raised) ?? $"^({text})";
    private static string Lower(string text) => Shift(text, Lowerable, Lowered) ?? $"_({text})";

    private static string? Shift(string text, string from, string to)
    {
        text = text.Replace('−', '-');
        return text.All(c => from.Contains(c)) ? string.Concat(text.Select(c => to[from.IndexOf(c)])) : null;
    }

    /// <summary>"x" + superscript "2" must not flatten to "x2". Text with no script form (the "st"
    /// of "1st") stays as typed.</summary>
    private static void ApplyVerticalAlignment(EnumValue<VerticalPositionValues>? alignment, StringBuilder output, int start)
    {
        if (alignment is null || output.Length == start) return;
        var text = output.ToString(start, output.Length - start);
        var shifted = alignment.Value == VerticalPositionValues.Superscript ? Shift(text, Raisable, Raised)
            : alignment.Value == VerticalPositionValues.Subscript ? Shift(text, Lowerable, Lowered)
            : null;
        if (shifted is null) return;
        output.Length = start;
        output.Append(shifted);
    }

    /// <summary>Tick/cross/box glyphs of the Wingdings fonts, which carry no Unicode text.</summary>
    private static string Symbol(SymbolChar symbol)
    {
        var code = symbol.Char?.Value?.ToUpperInvariant();
        return symbol.Font?.Value?.ToLowerInvariant() switch
        {
            "wingdings" => code switch
            {
                "F0FC" => "✓", "F0FB" => "✗", "F0FE" => "☑", "F0FD" => "☒", "F0A8" or "F06F" => "☐", _ => " ",
            },
            "wingdings 2" => code switch { "F050" => "✓", "F04F" => "✗", "F052" => "☑", "F0A3" => "☐", _ => " " },
            _ => " ",
        };
    }

    private static int? MarkerFor(
        MainDocumentPart main, A.Blip blip, List<ExtractedDocumentImage> images,
        Dictionary<string, int> markersByHash, int minImageBytes, int maxImageBytes, int maxImages)
    {
        if (blip.Embed?.Value is not { Length: > 0 } relationshipId) return null;

        OpenXmlPart part;
        try { part = main.GetPartById(relationshipId); }
        catch (ArgumentOutOfRangeException) { return null; } // dangling relationship id
        if (part is not ImagePart imagePart || ImageExtension(imagePart.ContentType) is not { } extension) return null;

        // Null means over the cap: the bounded read aborts the zip-entry decompression early
        // instead of inflating an arbitrarily large part into memory first.
        byte[]? content;
        using (var partStream = imagePart.GetStream(FileMode.Open, FileAccess.Read))
            content = ReadUpTo(partStream, maxImageBytes);
        if (content is null || content.Length < minImageBytes) return null;

        // No page/bounds information in DOCX — dedup by content hash only: the same picture
        // used twice yields one stored image referenced by one marker number.
        var hash = Convert.ToHexString(SHA256.HashData(content));
        if (markersByHash.TryGetValue(hash, out var marker)) return marker;
        if (images.Count >= maxImages) return null;
        marker = images.Count + 1;
        markersByHash[hash] = marker;
        images.Add(new ExtractedDocumentImage(marker, content, extension));
        return marker;
    }

    /// <summary>Trusted extension for an image part's declared content type; formats a browser
    /// can't render natively (emf/wmf/tiff…) return null and are skipped.</summary>
    private static string? ImageExtension(string contentType) => contentType.ToLowerInvariant() switch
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

    /// <summary>Replays Word's automatic list numbering, which lives in a separate part and is
    /// never part of the paragraph text.</summary>
    private sealed class Numbering
    {
        private readonly Dictionary<int, NumberingInstance> _instances = [];
        private readonly Dictionary<int, AbstractNum> _definitions = [];
        private readonly Dictionary<string, Style> _styles = [];
        private readonly Dictionary<int, int?[]> _counters = [];   // by abstract list: lists sharing one continue
        private readonly HashSet<int> _started = [];

        public Numbering(MainDocumentPart main)
        {
            if (main.NumberingDefinitionsPart?.Numbering is { } numbering)
            {
                foreach (var n in numbering.Elements<NumberingInstance>())
                    if (n.NumberID?.Value is { } id) _instances.TryAdd(id, n);
                foreach (var d in numbering.Elements<AbstractNum>())
                    if (d.AbstractNumberId?.Value is { } id) _definitions.TryAdd(id, d);
            }
            foreach (var style in main.StyleDefinitionsPart?.Styles?.Elements<Style>() ?? [])
                if (style.StyleId?.Value is { } id) _styles.TryAdd(id, style);
        }

        public string? Next(Paragraph paragraph)
        {
            if (Resolve(paragraph) is not var (numId, level) || !_instances.TryGetValue(numId, out var instance)
                || instance.AbstractNumId?.Val?.Value is not { } abstractId
                || !_definitions.TryGetValue(abstractId, out var definition)) return null;

            if (!_counters.TryGetValue(abstractId, out var counters)) _counters[abstractId] = counters = new int?[9];
            if (_started.Add(numId))
                foreach (var o in instance.Elements<LevelOverride>())
                    if (o.LevelIndex?.Value is >= 0 and < 9 and var i && o.StartOverrideNumberingValue?.Val?.Value is { } restart)
                        counters[i] = restart - 1;

            counters[level] = (counters[level] ?? Start(instance, definition, level) - 1) + 1;
            for (var deeper = level + 1; deeper < counters.Length; deeper++) counters[deeper] = null;

            var current = LevelOf(instance, definition, level);
            var format = current?.NumberingFormat?.Val?.Value ?? NumberFormatValues.Decimal;
            if (format == NumberFormatValues.None) return null;
            if (format == NumberFormatValues.Bullet) return "•";

            var text = current?.LevelText?.Val?.Value ?? $"%{level + 1}.";
            for (var i = 0; i <= level; i++)
            {
                if (!text.Contains($"%{i + 1}")) continue;
                var levelFormat = LevelOf(instance, definition, i)?.NumberingFormat?.Val?.Value ?? NumberFormatValues.Decimal;
                text = text.Replace($"%{i + 1}", Format(counters[i] ?? Start(instance, definition, i), levelFormat));
            }
            return text.Trim();
        }

        /// <summary>List id + level from the paragraph, else from its style chain. Id 0 means
        /// "numbering switched off here".</summary>
        private (int NumId, int Level)? Resolve(Paragraph paragraph)
        {
            var own = paragraph.ParagraphProperties?.NumberingProperties;
            var numId = own?.NumberingId?.Val?.Value;
            var level = own?.NumberingLevelReference?.Val?.Value;
            var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            for (var depth = 0; depth < 10 && styleId is not null && _styles.TryGetValue(styleId, out var style); depth++)
            {
                var inherited = style.StyleParagraphProperties?.NumberingProperties;
                numId ??= inherited?.NumberingId?.Val?.Value;
                level ??= inherited?.NumberingLevelReference?.Val?.Value;
                styleId = style.BasedOn?.Val?.Value;
            }
            return numId is > 0 ? (numId.Value, Math.Clamp(level ?? 0, 0, 8)) : null;
        }

        private static Level? LevelOf(NumberingInstance instance, AbstractNum definition, int level) =>
            instance.Elements<LevelOverride>().FirstOrDefault(o => o.LevelIndex?.Value == level)?.Level
            ?? definition.Elements<Level>().FirstOrDefault(l => l.LevelIndex?.Value == level);

        private static int Start(NumberingInstance instance, AbstractNum definition, int level) =>
            LevelOf(instance, definition, level)?.StartNumberingValue?.Val?.Value ?? 1;

        private const string Abjad = "أبجدهوزحطيكلمنسعفصقرشتثخذضظغ";
        private const string ArabicAlphabet = "أبتثجحخدذرزسشصضطظعغفقكلمنهوي";

        private static string Format(int value, NumberFormatValues format)
        {
            if (value > 0)
            {
                if (format == NumberFormatValues.LowerLetter) return new string((char)('a' + (value - 1) % 26), (value - 1) / 26 + 1);
                if (format == NumberFormatValues.UpperLetter) return new string((char)('A' + (value - 1) % 26), (value - 1) / 26 + 1);
                if (format == NumberFormatValues.LowerRoman) return Roman(value).ToLowerInvariant();
                if (format == NumberFormatValues.UpperRoman) return Roman(value);
                if (format == NumberFormatValues.ArabicAbjad) return Abjad[(value - 1) % Abjad.Length].ToString();
                if (format == NumberFormatValues.ArabicAlpha) return ArabicAlphabet[(value - 1) % ArabicAlphabet.Length].ToString();
            }
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Roman(int value)
        {
            (int Value, string Text)[] parts =
                [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
            var result = new StringBuilder();
            foreach (var (amount, text) in parts)
                for (; value >= amount; value -= amount) result.Append(text);
            return result.ToString();
        }
    }
}
