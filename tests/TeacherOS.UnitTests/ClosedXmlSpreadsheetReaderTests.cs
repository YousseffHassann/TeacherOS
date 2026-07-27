using ClosedXML.Excel;
using TeacherOS.Application.Common;
using TeacherOS.Infrastructure.Documents;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// Fixtures are built in memory with ClosedXML rather than committed as .xlsx binaries: the
/// expectations stay readable in the diff, and building them exercises the write side too.
/// </summary>
public class ClosedXmlSpreadsheetReaderTests
{
    private readonly ClosedXmlSpreadsheetReader _reader = new();

    private static MemoryStream Workbook(Action<IXLWorksheet> build, string sheetName = "Sheet1")
    {
        using var workbook = new XLWorkbook();
        build(workbook.Worksheets.Add(sheetName));
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task Reads_Header_And_Data_Rows_With_Sheet_Row_Numbers()
    {
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("B1").Value = "Grade";
            ws.Cell("A2").Value = "Ahmed Hassan";
            ws.Cell("B2").Value = "Grade 10";
        });

        var grid = await _reader.ReadAsync(file);

        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal(1, grid.Rows[0].RowNumber);
        Assert.Equal("Name", grid.Rows[0].Cell(0));
        Assert.Equal(2, grid.Rows[1].RowNumber);
        Assert.Equal("Ahmed Hassan", grid.Rows[1].Cell(0));
    }

    [Fact]
    public async Task Keeps_Leading_Zero_When_Phone_Is_Stored_As_Text()
    {
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("B1").Value = "Phone";
            ws.Cell("A2").Value = "Ahmed Hassan";
            ws.Cell("B2").SetValue("01012345678"); // text, as a careful teacher would enter it
        });

        var grid = await _reader.ReadAsync(file);

        Assert.Equal("01012345678", grid.Rows[1].Cell(1));
    }

    [Fact]
    public async Task Reads_Numeric_Phone_Without_Scientific_Notation()
    {
        // The common case: the column is General, so Excel stored a number. The leading zero is
        // already gone at this point — the reader's job is only to not make it worse.
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("B1").Value = "Phone";
            ws.Cell("A2").Value = "Ahmed Hassan";
            ws.Cell("B2").Value = 1012345678d;
        });

        var grid = await _reader.ReadAsync(file);

        Assert.Equal("1012345678", grid.Rows[1].Cell(1));
    }

    [Fact]
    public async Task Propagates_Merged_Cell_Value_To_Every_Cell_In_The_Block()
    {
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("B1").Value = "Grade";
            ws.Cell("A2").Value = "Ahmed Hassan";
            ws.Cell("A3").Value = "Mona Ali";
            ws.Cell("B2").Value = "Grade 10";
            ws.Range("B2:B3").Merge(); // one grade spanning two students
        });

        var grid = await _reader.ReadAsync(file);

        Assert.Equal("Grade 10", grid.Rows[1].Cell(1));
        Assert.Equal("Grade 10", grid.Rows[2].Cell(1));
    }

    [Fact]
    public async Task Skips_Blank_Rows_But_Keeps_Real_Row_Numbers()
    {
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("A2").Value = "Ahmed Hassan";
            // row 3 deliberately empty
            ws.Cell("A4").Value = "Mona Ali";
        });

        var grid = await _reader.ReadAsync(file);

        Assert.Equal([1, 2, 4], grid.Rows.Select(r => r.RowNumber));
    }

    [Fact]
    public async Task Prefers_The_First_Visible_Worksheet()
    {
        using var workbook = new XLWorkbook();
        var hidden = workbook.Worksheets.Add("Hidden");
        hidden.Cell("A1").Value = "ignore me";
        hidden.Visibility = XLWorksheetVisibility.Hidden;
        workbook.Worksheets.Add("Roster").Cell("A1").Value = "Name";

        using var file = new MemoryStream();
        workbook.SaveAs(file);
        file.Position = 0;

        var grid = await _reader.ReadAsync(file);

        Assert.Equal("Name", grid.Rows[0].Cell(0));
    }

    [Fact]
    public async Task Rejects_Empty_File()
    {
        using var empty = new MemoryStream();
        var ex = await Assert.ThrowsAsync<ConflictException>(() => _reader.ReadAsync(empty));
        Assert.Contains("empty", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Rejects_Legacy_Xls_With_Actionable_Advice()
    {
        // OLE2 compound-file signature, which is what a real .xls starts with.
        using var ole2 = new MemoryStream([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[64]]);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => _reader.ReadAsync(ole2));

        Assert.Contains(".xls", ex.Message);
        Assert.Contains("save as", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Detects_Password_Protected_Workbook_Separately_From_Legacy_Xls()
    {
        // An encrypted OOXML package is also an OLE2 file, but carries an "EncryptedPackage"
        // stream — telling the teacher to "save as .xlsx" would be advice that can never work.
        var name = System.Text.Encoding.Unicode.GetBytes("EncryptedPackage");
        using var encrypted = new MemoryStream(
            [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[512], .. name, .. new byte[64]]);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => _reader.ReadAsync(encrypted));

        Assert.Contains("password", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Rejects_A_File_That_Is_Not_A_Spreadsheet()
    {
        using var pdf = new MemoryStream("%PDF-1.7 not a spreadsheet"u8.ToArray());

        var ex = await Assert.ThrowsAsync<ConflictException>(() => _reader.ReadAsync(pdf));

        Assert.Contains("Excel", ex.Message);
    }

    [Fact]
    public async Task Rejects_A_Workbook_With_No_Data()
    {
        using var file = Workbook(_ => { });

        await Assert.ThrowsAsync<ConflictException>(() => _reader.ReadAsync(file));
    }

    [Fact]
    public async Task Keeps_Arabic_Diacritics_Which_The_Name_Validator_Allows()
    {
        const string withTashkeel = "مُحَمَّد حَسَن";
        using var file = Workbook(ws =>
        {
            ws.Cell("A1").Value = "Name";
            ws.Cell("A2").Value = withTashkeel;
        });

        var grid = await _reader.ReadAsync(file);

        // Stripping these would silently alter the student's recorded name for no benefit.
        Assert.Equal(withTashkeel, grid.Rows[1].Cell(0));
    }
}
