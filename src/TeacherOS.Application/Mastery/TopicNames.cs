using System.Globalization;
using System.Text;

namespace TeacherOS.Application.Mastery;

/// <summary>
/// Spots topic names that are probably the same topic typed twice ("Ratio" / "Ratios",
/// "النسبة" / "نسبة", "Simple equations" / "Simple Equation"), so the topics page can offer a
/// merge. Pure and deliberately cautious: it suggests, the teacher decides.
/// </summary>
public static class TopicNames
{
    /// <summary>
    /// A comparison key: lower case, punctuation and extra spaces gone, Arabic spelling variants
    /// folded (hamza seats, taa marbuta, alef maqsura, diacritics, tatweel), the Arabic article
    /// "ال" and an English plural "s" dropped from each word.
    /// </summary>
    public static string Key(string name)
    {
        var words = new List<string>();
        foreach (var raw in Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = raw;
            if (word.Length > 3 && word.StartsWith("ال", StringComparison.Ordinal)) word = word[2..];
            if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) word = word[..^1];
            words.Add(word);
        }
        return string.Join(' ', words);
    }

    /// <summary>Whether two names likely mean the same topic: the same key, or keys of five or
    /// more letters one typo apart.</summary>
    public static bool LikelySame(string a, string b)
    {
        var x = Key(a);
        var y = Key(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (x == y) return true;
        return Math.Min(x.Length, y.Length) >= 5 && Distance(x, y) <= 1;
    }

    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.NonSpacingMark) continue;          // Latin accents, Arabic harakat
            builder.Append(c switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ـ' => '\0',                                                    // tatweel
                _ when char.IsLetterOrDigit(c) => c,
                _ => ' '
            });
        }
        return string.Join(' ', builder.ToString().Replace("\0", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Levenshtein distance (small strings only).</summary>
    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            previous = current;
        }
        return previous[b.Length];
    }
}
