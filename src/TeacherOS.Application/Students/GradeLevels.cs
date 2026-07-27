using System.Text;

namespace TeacherOS.Application.Students;

public enum GradeStage
{
    Kg = 1,
    Primary = 2,
    Prep = 3,
    Secondary = 4,
}

/// <summary>
/// The Egyptian school ladder, and the matcher that maps free text onto it.
///
/// A server-side twin of <c>web/src/app/core/grade-levels.ts</c>. It exists because roster import
/// is the one entry point that can write a student without anyone opening the student form: if
/// only the browser normalized, an imported "Grade 10" would be stored verbatim while the same
/// student typed into the form was stored as "Secondary 1", and the two spellings would never
/// group together. Normalizing here also means the review table shows exactly what will be
/// created — the alternative (normalizing only for display) shows one grade and saves another.
///
/// <c>Student.GradeLevel</c> stays free text and the stored form is the English label, so anything
/// that reads it without translating — AI context, WhatsApp copy, exports — still reads as a grade.
/// Keep the two files in step; <c>GradeLevelsTests</c> mirrors <c>grade-levels.spec.ts</c>.
/// </summary>
public static class GradeLevels
{
    private static readonly string[] Ladder =
    [
        "Primary 1", "Primary 2", "Primary 3", "Primary 4", "Primary 5", "Primary 6",
        "Preparatory 1", "Preparatory 2", "Preparatory 3",
        "Secondary 1", "Secondary 2", "Secondary 3",
    ];

    private static readonly string[] All =
    [
        "KG 1", "KG 2",
        .. Ladder,
    ];

    private static readonly Dictionary<GradeStage, int> StageSize = new()
    {
        [GradeStage.Kg] = 2, [GradeStage.Primary] = 6, [GradeStage.Prep] = 3, [GradeStage.Secondary] = 3,
    };

    private static readonly Dictionary<GradeStage, string> StagePrefix = new()
    {
        [GradeStage.Kg] = "KG", [GradeStage.Primary] = "Primary",
        [GradeStage.Prep] = "Preparatory", [GradeStage.Secondary] = "Secondary",
    };

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    /// <summary>Folded spellings that resolve straight to a canonical value, plus the shorthand
    /// teachers actually type.</summary>
    private static readonly Dictionary<string, string> Aliases = BuildAliases();

    private static Dictionary<string, string> BuildAliases()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in All) map[Fold(value)] = value;

        for (var year = 1; year <= Ladder.Length; year++)
        {
            map[$"g{year}"] = Ladder[year - 1];
            map[$"grade {year}"] = Ladder[year - 1];
        }
        for (var n = 1; n <= 6; n++) map[$"p{n}"] = $"Primary {n}";
        for (var n = 1; n <= 3; n++) map[$"prep{n}"] = $"Preparatory {n}";
        for (var n = 1; n <= 3; n++)
        {
            map[$"sec{n}"] = $"Secondary {n}";
            map[$"s{n}"] = $"Secondary {n}";
        }
        for (var n = 1; n <= 2; n++) map[$"kg{n}"] = $"KG {n}";

        return map;
    }

    /// <summary>Ordinal words, folded and without the definite article.</summary>
    private static readonly Dictionary<string, int> Ordinals = new(StringComparer.Ordinal)
    {
        ["first"] = 1, ["second"] = 2, ["third"] = 3, ["fourth"] = 4, ["fifth"] = 5, ["sixth"] = 6,
        ["اول"] = 1, ["اولي"] = 1, ["ثاني"] = 2, ["ثانيه"] = 2, ["ثالث"] = 3, ["ثالثه"] = 3,
        ["رابع"] = 4, ["رابعه"] = 4, ["خامس"] = 5, ["خامسه"] = 5, ["سادس"] = 6, ["سادسه"] = 6,
    };

    /// <summary>Words carrying no information once the stage and the number are known.</summary>
    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "the", "grade", "class", "year", "level", "stage", "school",
        "صف", "سنه", "مرحله", "فرقه", "مستوي", "دراسي", "دراسيه", "اطفال", "ه",
    };

    /// <summary>True when the value is exactly one of the catalog's stored forms.</summary>
    public static bool IsKnown(string? value) => value is not null && Known.Contains(value);

    public static IReadOnlyList<string> Catalog => All;

    /// <summary>
    /// Map free text onto a catalog value. Anything not recognized with confidence is returned
    /// trimmed but otherwise untouched, so an unrecognized grade is never rewritten into a wrong
    /// one — "Nour Center group B" and "Primary 9" both survive intact.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        var folded = Fold(trimmed);
        if (folded.Length == 0) return trimmed;

        if (Aliases.TryGetValue(folded, out var alias)) return alias;

        GradeStage? stage = null;
        int? number = null;

        foreach (var token in folded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            // Arabic glues the article on: "الثانوي", "الاول".
            var word = token.Length > 2 && token.StartsWith("ال", StringComparison.Ordinal)
                ? token[2..]
                : token;

            if (StageOf(word) is { } tokenStage)
            {
                stage ??= tokenStage;
                continue;
            }

            if (word.All(char.IsAsciiDigit))
            {
                // A number too large to be a year is not a grade at all.
                if (!int.TryParse(word, out var parsed)) return trimmed;
                number ??= parsed;
                continue;
            }

            if (Ordinals.TryGetValue(word, out var ordinal))
            {
                number ??= ordinal;
                continue;
            }

            if (Filler.Contains(word)) continue;

            // An unrecognized word means this is something else entirely ("Nour Center list").
            return trimmed;
        }

        if (number is null) return trimmed;
        // A named stage wins: "Primary 9" is a typo, not year 9 of the ladder, so leave it alone.
        return stage is { } resolved
            ? OptionFor(resolved, number.Value) ?? trimmed
            : LadderValue(number.Value) ?? trimmed;
    }

    /// <summary>
    /// Casefold for matching: Arabic-Indic digits to Latin, diacritics and tatweel dropped, hamza
    /// variants folded onto bare alef, ى to ي and ة to ه, punctuation to spaces. Lets
    /// "الصف الأوَّل الثانوي", "اولى ثانوي" and "1 ثانوي" all reduce to comparable tokens.
    /// </summary>
    private static string Fold(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        foreach (var original in raw.ToLowerInvariant())
        {
            var ch = original switch
            {
                >= (char)0x0660 and <= (char)0x0669 => (char)('0' + (original - 0x0660)), // ٠-٩
                >= (char)0x06F0 and <= (char)0x06F9 => (char)('0' + (original - 0x06F0)), // ۰-۹
                _ => original,
            };

            // Dropped outright rather than turned into a space: they sit inside a word.
            if (ch is >= (char)0x064B and <= (char)0x0652 or (char)0x0640) continue;

            ch = ch switch
            {
                (char)0x0623 or (char)0x0625 or (char)0x0622 or (char)0x0671 => (char)0x0627, // أ إ آ ٱ
                (char)0x0649 => (char)0x064A,                                                 // ى
                (char)0x0629 => (char)0x0647,                                                 // ة
                _ => ch,
            };

            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static GradeStage? StageOf(string word)
    {
        if (word == "kg" || word.Contains("kindergarten", StringComparison.Ordinal)
            || word.Contains("روض", StringComparison.Ordinal) || word.Contains("رياض", StringComparison.Ordinal))
            return GradeStage.Kg;

        if (word.Contains("primary", StringComparison.Ordinal) || word.Contains("ابتدائ", StringComparison.Ordinal))
            return GradeStage.Primary;

        if (word.Contains("prep", StringComparison.Ordinal) || word.Contains("middle", StringComparison.Ordinal)
            || word.Contains("اعداد", StringComparison.Ordinal))
            return GradeStage.Prep;

        if (word.Contains("secondary", StringComparison.Ordinal) || word == "high"
            || word.Contains("ثانو", StringComparison.Ordinal))
            return GradeStage.Secondary;

        return null;
    }

    private static string? OptionFor(GradeStage stage, int number) =>
        number >= 1 && number <= StageSize[stage] ? $"{StagePrefix[stage]} {number}" : null;

    private static string? LadderValue(int year) =>
        year >= 1 && year <= Ladder.Length ? Ladder[year - 1] : null;
}
