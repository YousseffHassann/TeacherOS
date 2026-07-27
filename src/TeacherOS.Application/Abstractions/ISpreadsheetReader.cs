namespace TeacherOS.Application.Abstractions;

/// <summary>One row of a sheet. <see cref="RowNumber"/> is the 1-based row number as it appears
/// in Excel, so a validation error can tell the teacher exactly which line to fix.</summary>
public sealed record SheetRow(int RowNumber, IReadOnlyList<string> Cells)
{
    /// <summary>Cell at <paramref name="index"/>, or empty when the row is short — sheets are
    /// ragged and a trailing empty cell is simply absent from the used range.</summary>
    public string Cell(int index) => index >= 0 && index < Cells.Count ? Cells[index] : string.Empty;

    public bool IsBlank => Cells.All(string.IsNullOrWhiteSpace);
}

/// <summary>The used range of one worksheet, every value already rendered to the string Excel
/// displays (so a phone stays 01012345678 rather than 1.01E+10). Which row is the header is a
/// caller concern — it depends on the columns the caller knows how to name.</summary>
public sealed record SheetGrid(IReadOnlyList<SheetRow> Rows);

/// <summary>Reads a spreadsheet upload into rows of display strings. Implementations must be
/// hostile-input safe: the file is attacker-supplied, so they cap decompressed size, rows and
/// columns before materializing anything, and never evaluate formulas.</summary>
public interface ISpreadsheetReader
{
    /// <summary>Read the used range of the first visible worksheet.</summary>
    /// <exception cref="Common.ConflictException">
    /// The file is not a readable .xlsx (wrong format, password-protected, corrupt, empty, or
    /// past a safety cap). The message is bilingual and safe to show the teacher.
    /// </exception>
    Task<SheetGrid> ReadAsync(Stream content, CancellationToken ct = default);
}
