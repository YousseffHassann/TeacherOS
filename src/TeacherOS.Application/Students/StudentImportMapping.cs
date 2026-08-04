using System.Text;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Application.Students;

/// <summary>A column of the roster we know how to read.</summary>
public enum StudentColumn
{
    /// <summary>A single name column whose script we work out from the data.</summary>
    NameFull = 1,
    NameFullEn = 2,
    NameFullAr = 3,
    FirstNameEn = 4,
    LastNameEn = 5,
    FirstNameAr = 6,
    LastNameAr = 7,
    GradeLevel = 8,
    PhoneNumber = 9,
    ExternalCode = 10,
    Gender = 11,
    ParentPhoneNumber = 12,
}

/// <summary>Which sheet column each field was found in, plus the headers we did not recognize.</summary>
public sealed record ColumnMap(
    IReadOnlyDictionary<StudentColumn, int> Columns,
    IReadOnlyList<string> UnmappedHeaders)
{
    public int? IndexOf(StudentColumn column) => Columns.TryGetValue(column, out var i) ? i : null;

    public bool HasAnyName =>
        Columns.ContainsKey(StudentColumn.NameFull) ||
        Columns.ContainsKey(StudentColumn.NameFullEn) ||
        Columns.ContainsKey(StudentColumn.NameFullAr) ||
        Columns.ContainsKey(StudentColumn.FirstNameEn) ||
        Columns.ContainsKey(StudentColumn.FirstNameAr);
}

/// <summary>
/// Turns a raw sheet into mapped columns. Header matching is deliberately deterministic: teachers
/// name these columns in a handful of predictable ways in Arabic and English, and an alias table
/// is cheaper, faster and more debuggable than asking a model to guess — the review screen lets
/// the teacher fix anything it gets wrong.
/// </summary>
public static class StudentImportMapper
{
    /// <summary>How many rows to search for the header. Teachers put logos and titles above it.</summary>
    private const int HeaderSearchRows = 10;

    private static readonly Dictionary<string, StudentColumn> Aliases = BuildAliases();

    private static Dictionary<string, StudentColumn> BuildAliases()
    {
        var map = new Dictionary<string, StudentColumn>(StringComparer.Ordinal);

        void Add(StudentColumn column, params string[] aliases)
        {
            foreach (var alias in aliases) map[NormalizeHeader(alias)] = column;
        }

        Add(StudentColumn.NameFull,
            "name", "student", "student name", "students", "full name", "fullname", "student full name",
            "الاسم", "اسم", "اسم الطالب", "الطالب", "اسم الطالبة", "الاسم بالكامل", "الاسم رباعي", "اسم الطالب رباعي");
        Add(StudentColumn.NameFullEn,
            "english name", "name en", "name (english)", "student name english", "latin name",
            "الاسم بالانجليزية", "الاسم بالانجليزي", "الاسم انجليزي", "اسم الطالب بالانجليزية");
        Add(StudentColumn.NameFullAr,
            "arabic name", "name ar", "name (arabic)", "student name arabic",
            "الاسم بالعربية", "الاسم بالعربي", "الاسم عربي", "اسم الطالب بالعربية");
        Add(StudentColumn.FirstNameEn,
            "first name", "firstname", "first", "given name", "forename");
        Add(StudentColumn.LastNameEn,
            "last name", "lastname", "last", "surname", "family name", "second name");
        Add(StudentColumn.FirstNameAr,
            "الاسم الاول", "الاسم الاول بالعربية", "الاسم الشخصي");
        Add(StudentColumn.LastNameAr,
            "اسم العائلة", "الاسم الاخير", "اللقب", "العائلة", "اسم العيلة");
        Add(StudentColumn.GradeLevel,
            "grade", "grade level", "gradelevel", "class", "year", "level", "stage", "form",
            "الصف", "الصف الدراسي", "المرحلة", "المرحلة الدراسية", "السنة", "السنة الدراسية", "الفصل", "المستوى");
        Add(StudentColumn.PhoneNumber,
            "phone", "phone number", "phonenumber", "mobile", "mobile number", "tel", "telephone",
            "contact", "contact number", "whatsapp", "whatsapp number",
            "الهاتف", "رقم الهاتف", "التليفون", "رقم التليفون", "الموبايل", "رقم الموبايل",
            "الجوال", "رقم الجوال", "المحمول", "رقم المحمول", "واتساب", "رقم الواتساب", "رقم التواصل");
        Add(StudentColumn.ParentPhoneNumber,
            "parent phone", "parent phone number", "guardian phone", "guardian phone number", "guardian number",
            "رقم ولي الامر", "هاتف ولي الامر", "رقم هاتف ولي الامر", "موبايل ولي الامر", "رقم موبايل ولي الامر");
        Add(StudentColumn.Gender,
            "gender", "sex", "student gender", "النوع", "الجنس", "نوع الطالب", "جنس الطالب");
        Add(StudentColumn.ExternalCode,
            "code", "student code", "student id", "student number", "student no", "id number",
            "external code", "reference code", "reference number",
            "الكود", "كود", "كود الطالب", "رقم الطالب", "رقم الكود", "الرقم التعريفي", "الرقم المرجعي",
            "كود خارجي", "الكود الخارجي", "رقم خارجي", "الرقم الخارجي");

        return map;
    }

    /// <summary>
    /// Fold a header down to something matchable: case, punctuation, spacing and Arabic
    /// orthographic variation all differ between two sheets that mean the same thing.
    /// This folding is for HEADER MATCHING ONLY — never apply it to a student's name.
    /// </summary>
    public static string NormalizeHeader(string header)
    {
        var builder = new StringBuilder(header.Length);
        foreach (var raw in header.Trim().ToLowerInvariant())
        {
            var ch = raw;

            // Drop tashkeel and tatweel: "الصَّف" and "الصف" are the same header.
            if (ch is >= (char)0x064B and <= (char)0x0652 or (char)0x0640) continue;

            // Fold the alef/ya/ta-marbuta variants teachers mix freely.
            ch = ch switch
            {
                (char)0x0623 or (char)0x0625 or (char)0x0622 or (char)0x0671 => (char)0x0627, // أ إ آ ٱ → ا
                (char)0x0649 => (char)0x064A,                                                 // ى → ي
                (char)0x0629 => (char)0x0647,                                                 // ة → ه
                _ => ch,
            };

            // Keep letters and digits only — drops spaces, colons, slashes, underscores, "#".
            if (char.IsLetterOrDigit(ch)) builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The header is the row in the top <see cref="HeaderSearchRows"/> that recognizes the MOST
    /// columns, and must name at least one of them. Earliest wins a tie.
    ///
    /// Picking the best row rather than the first acceptable one is what lets a title banner sit
    /// above the table: "Nour Center — Grade 10 roster" matches no alias at all, so it scores
    /// zero. Requiring only one recognized column is what lets a roster be a single name column,
    /// which is a perfectly ordinary way for a teacher to hand over a class list.
    /// </summary>
    public static (SheetRow Header, ColumnMap Map)? FindHeader(SheetGrid grid)
    {
        (SheetRow Row, ColumnMap Map)? best = null;

        foreach (var row in grid.Rows.Take(HeaderSearchRows))
        {
            var map = MapColumns(row.Cells);
            if (!map.HasAnyName) continue;
            if (best is null || map.Columns.Count > best.Value.Map.Columns.Count) best = (row, map);
        }

        return best;
    }

    public static ColumnMap MapColumns(IReadOnlyList<string> headers)
    {
        var columns = new Dictionary<StudentColumn, int>();
        var unmapped = new List<string>();

        for (var i = 0; i < headers.Count; i++)
        {
            var header = headers[i];
            if (string.IsNullOrWhiteSpace(header)) continue;

            // First alias wins: a sheet with both "Name" and "Student Name" should not have the
            // second silently replace the first.
            if (Aliases.TryGetValue(NormalizeHeader(header), out var column))
            {
                if (!columns.ContainsKey(column)) columns[column] = i;
                else unmapped.Add(header);
            }
            else
            {
                unmapped.Add(header);
            }
        }

        return new ColumnMap(columns, unmapped);
    }

    /// <summary>True when the text is predominantly Arabic letters.</summary>
    public static bool IsArabic(string value) => ScriptShare(value, IsArabicLetter) > 0.5;

    /// <summary>True when the text is predominantly Latin letters.</summary>
    public static bool IsLatin(string value) => ScriptShare(value, char.IsAsciiLetter) > 0.5;

    /// <summary>Canonicalize the common English and Arabic roster values used by the student UI.</summary>
    public static string? NormalizeGender(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;

        return NormalizeHeader(trimmed) switch
        {
            "male" or "m" or "boy" or "ذكر" or "ولد" => "Male",
            "female" or "f" or "girl" or "انثي" or "بنت" => "Female",
            _ => trimmed,
        };
    }

    private static bool IsArabicLetter(char ch) => ch is >= (char)0x0620 and <= (char)0x064A;

    private static double ScriptShare(string value, Func<char, bool> predicate)
    {
        var letters = value.Count(char.IsLetter);
        return letters == 0 ? 0 : (double)value.Count(predicate) / letters;
    }

    /// <summary>
    /// Split a full name into first + rest. Egyptian rosters carry three or four names in one
    /// cell ("أحمد محمد حسن"), and both name validators allow spaces, so the tail stays intact.
    /// Returns null when there is only one token and we therefore cannot fill both fields.
    /// </summary>
    public static (string First, string Last)? SplitFullName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length < 2 ? null : (parts[0], string.Join(' ', parts[1..]));
    }

    /// <summary>
    /// Restore the leading zero Excel eats when a phone column is formatted as General: the cell
    /// held 01012345678, Excel stored 1012345678, and no display format brings the zero back.
    /// This matters because WhatsAppLink.TryNormalize only prepends the country code for strings
    /// starting with '0' — a bare 10-digit number is long enough to pass its length check and
    /// would be messaged verbatim, i.e. to the wrong person.
    /// </summary>
    public static (string? Phone, bool Repaired) RepairPhone(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0) return (null, false);

        // Only touch values that are purely digits; "+20 100…" and "0100-123-4567" are already
        // unambiguous and must be left exactly as the teacher typed them.
        if (!value.All(char.IsAsciiDigit)) return (value, false);

        // Egyptian mobiles are 11 digits beginning 01; losing the zero yields 10 beginning 1.
        return value.Length == 10 && value[0] == '1'
            ? ("0" + value, true)
            : (value, false);
    }
}
