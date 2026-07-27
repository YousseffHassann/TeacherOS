using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Reads .xlsx rosters with ClosedXML. Pure managed (a .xlsx is a ZIP of XML), so unlike the
/// Office→PDF path this needs no external service and runs in-process on shared IIS.
///
/// Everything here treats the upload as hostile: the format is checked by magic bytes rather
/// than by the trivially-spoofed extension/content-type, the compressed payload is measured
/// before it is inflated, and the row/column caps are applied while streaming rather than after.
/// </summary>
public sealed class ClosedXmlSpreadsheetReader : ISpreadsheetReader
{
    /// <summary>Rows past this are ignored — well beyond any real roster, and the point where the
    /// in-memory DOM stops being cheap on a shared worker.</summary>
    private const int MaxRows = 2_000;

    /// <summary>Columns past this are ignored. A dimension bomb can claim 16,384.</summary>
    private const int MaxColumns = 64;

    /// <summary>Total inflated bytes allowed across the package. A few MB of XLSX can declare
    /// hundreds of MB of shared strings.</summary>
    private const long MaxInflatedBytes = 80L * 1024 * 1024;

    /// <summary>Inflated:compressed ratio allowed before the file is treated as a zip bomb.</summary>
    private const long MaxCompressionRatio = 200;

    public async Task<SheetGrid> ReadAsync(Stream content, CancellationToken ct = default)
    {
        // ClosedXML needs a seekable stream, and every guard below re-reads from the start.
        var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        if (buffer.Length == 0) throw Rejected("The file is empty.", "الملف فارغ.");

        GuardFormat(buffer);
        GuardZipBomb(buffer);

        buffer.Position = 0;
        try
        {
            using var workbook = new XLWorkbook(buffer);
            var sheet = workbook.Worksheets.FirstOrDefault(s => s.Visibility == XLWorksheetVisibility.Visible)
                ?? workbook.Worksheets.FirstOrDefault()
                ?? throw Rejected(
                    "The workbook has no worksheets.",
                    "لا يحتوي الملف على أي أوراق عمل.");

            return new SheetGrid(ReadRows(sheet, ct));
        }
        catch (ConflictException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Corrupt package, unsupported part, ClosedXML parse failure — all indistinguishable
            // to the teacher, and none of them actionable beyond "re-save it".
            throw Rejected(
                $"The spreadsheet could not be read ({ex.GetType().Name}). Open it in Excel and re-save as .xlsx.",
                "تعذّرت قراءة الملف. افتحه في Excel ثم احفظه من جديد بصيغة .xlsx.");
        }
    }

    private static List<SheetRow> ReadRows(IXLWorksheet sheet, CancellationToken ct)
    {
        var used = sheet.RangeUsed();
        if (used is null)
            throw Rejected("The sheet is empty.", "الورقة فارغة.");

        var firstColumn = used.RangeAddress.FirstAddress.ColumnNumber;
        var lastColumn = Math.Min(used.RangeAddress.LastAddress.ColumnNumber, firstColumn + MaxColumns - 1);

        var rows = new List<SheetRow>();
        foreach (var rangeRow in used.RowsUsed())
        {
            ct.ThrowIfCancellationRequested();
            if (rows.Count >= MaxRows) break;

            var sheetRow = rangeRow.WorksheetRow();
            var cells = new List<string>(lastColumn - firstColumn + 1);
            for (var column = firstColumn; column <= lastColumn; column++)
                cells.Add(ReadCell(sheetRow.Cell(column)));

            // RowsUsed() already skips wholly-empty rows, but a row of only formatting survives it.
            var row = new SheetRow(sheetRow.RowNumber(), cells);
            if (!row.IsBlank) rows.Add(row);
        }

        if (rows.Count == 0)
            throw Rejected("The sheet has no data rows.", "لا توجد صفوف بيانات في الورقة.");

        return rows;
    }

    /// <summary>
    /// The displayed string for a cell, which is what makes phone numbers survive: Excel stores
    /// 01012345678 as text (or as a number with a display format) and GetFormattedString() honours
    /// the format, where GetValue&lt;string&gt;() would hand back scientific notation.
    /// </summary>
    private static string ReadCell(IXLCell cell)
    {
        // A merged block holds its value only on the anchor cell; every other cell reads blank.
        // Google Sheets exports use merged banners constantly, and teachers merge name columns.
        if (cell.IsMerged())
        {
            var anchor = cell.MergedRange()?.FirstCell();
            if (anchor is not null) cell = anchor;
        }

        string raw;
        try
        {
            raw = cell.GetFormattedString();
        }
        catch
        {
            // GetFormattedString() evaluates formulas and throws on functions it cannot compute —
            // IMPORTRANGE / GOOGLETRANSLATE / ARRAYFORMULA are routine in exported rosters. The
            // cached value is whatever the sheet last displayed, which is what we want anyway.
            try
            {
                raw = cell.CachedValue.ToString() ?? string.Empty;
            }
            catch
            {
                raw = string.Empty;
            }
        }

        return Clean(raw);
    }

    /// <summary>
    /// Strip the invisible characters Excel and Google Sheets leak into exports. Deliberately does
    /// NOT touch tashkeel (U+064B–U+0652) or tatweel (U+0640): the Arabic name validator explicitly
    /// permits them, so removing them would silently alter a student's recorded name.
    /// </summary>
    private static string Clean(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            // Compared as code points: writing these as literals bakes invisible characters
            // into the source, where the next editor to touch the file silently loses them.
            var skip = ch == 0x00A0                      // NBSP
                || ch == 0xFEFF                          // BOM / ZWNBSP
                || (ch >= 0x200B && ch <= 0x200F)        // ZWSP, ZWNJ, ZWJ, LRM, RLM
                || (ch >= 0x202A && ch <= 0x202E);       // bidi embedding / override
            if (!skip) builder.Append(ch);
        }

        // Collapse the runs of whitespace that survive a copy-paste out of a PDF or a web page.
        return string.Join(' ', builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Classify by magic bytes. The browser sends the OOXML content type for .xlsx but
    /// it is caller-controlled, and the extension is just a file name.</summary>
    private static void GuardFormat(MemoryStream buffer)
    {
        Span<byte> header = stackalloc byte[8];
        buffer.Position = 0;
        var read = buffer.Read(header);
        buffer.Position = 0;

        if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04)
            return; // PK\x03\x04 — a ZIP, i.e. an OOXML package.

        // D0 CF 11 E0 A1 B1 1A E1 — OLE2 compound file. That is either a legacy .xls or an
        // encrypted OOXML package, and the two need completely different advice.
        var isOle2 = read >= 8
            && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0
            && header[4] == 0xA1 && header[5] == 0xB1 && header[6] == 0x1A && header[7] == 0xE1;

        if (isOle2)
        {
            throw IsEncryptedPackage(buffer)
                ? Rejected(
                    "The file is password-protected. Remove the password in Excel and upload it again.",
                    "الملف محمي بكلمة مرور. أزل الحماية من Excel ثم ارفعه مرة أخرى.")
                : Rejected(
                    "This is an old .xls file. Open it in Excel and save as .xlsx.",
                    "هذا ملف .xls قديم. افتحه في Excel واحفظه بصيغة .xlsx.");
        }

        throw Rejected(
            "That is not an Excel file. Upload a .xlsx spreadsheet.",
            "هذا ليس ملف Excel. ارفع ملف .xlsx.");
    }

    /// <summary>An OPC-encrypted workbook stores the real package in a CFB stream literally named
    /// "EncryptedPackage" — the name is UTF-16LE in the directory entries near the head.</summary>
    private static bool IsEncryptedPackage(MemoryStream buffer)
    {
        var probeLength = (int)Math.Min(buffer.Length, 16 * 1024);
        var probe = new byte[probeLength];
        buffer.Position = 0;
        _ = buffer.Read(probe, 0, probeLength);
        buffer.Position = 0;

        return Encoding.Unicode.GetString(probe).Contains("EncryptedPackage", StringComparison.Ordinal);
    }

    /// <summary>Measure the declared inflated size before handing the package to a DOM parser.
    /// A 3 MB upload can otherwise expand into hundreds of MB of shared strings.</summary>
    private static void GuardZipBomb(MemoryStream buffer)
    {
        buffer.Position = 0;
        try
        {
            using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
            long inflated = 0, compressed = 0;
            foreach (var entry in archive.Entries)
            {
                inflated += entry.Length;
                compressed += entry.CompressedLength;
                if (inflated > MaxInflatedBytes) throw TooLarge();
            }

            if (compressed > 0 && inflated / compressed > MaxCompressionRatio) throw TooLarge();
        }
        catch (InvalidDataException)
        {
            throw Rejected(
                "The file is corrupt and could not be opened.",
                "الملف تالف وتعذّر فتحه.");
        }
        finally
        {
            buffer.Position = 0;
        }
    }

    private static ConflictException TooLarge() => Rejected(
        "The spreadsheet is too large to process. Split it into smaller files.",
        "الملف كبير جدًا للمعالجة. قسّمه إلى ملفات أصغر.");

    private static ConflictException Rejected(string english, string arabic) =>
        new(ValidationMessages.L(english, arabic));
}
