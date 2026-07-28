using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Ai;

namespace TeacherOS.Application.Students;

/// <summary>One name that needs its other script filled in.</summary>
/// <param name="Index">Position in the request, echoed back by the model.</param>
/// <param name="Source">The name we have.</param>
/// <param name="ToArabic">true: Latin → Arabic. false: Arabic → Latin.</param>
public sealed record TransliterationItem(int Index, string Source, bool ToArabic);

public interface INameTransliterator
{
    /// <summary>Best-effort. The returned map is keyed by <see cref="TransliterationItem.Index"/>
    /// and may omit entries the model declined or mangled — callers must handle a miss.</summary>
    Task<IReadOnlyDictionary<int, string>> TransliterateAsync(
        IReadOnlyList<TransliterationItem> items, CancellationToken ct = default);
}

/// <summary>
/// Fills the missing half of a bilingual student name. Rosters almost always carry one script,
/// but <see cref="CreateStudentRequestValidator"/> requires both, so without this nearly every
/// real sheet would be rejected wholesale.
///
/// One batched call per import — names are short, so a 150-row roster is a single cheap request
/// rather than 150. The teacher reviews and edits every generated name before anything is written.
/// </summary>
public sealed class NameTransliterator(
    IAiCompletionProvider ai,
    ILogger<NameTransliterator> logger) : INameTransliterator
{
    /// <summary>Names per request. Keeps one oversized roster from blowing the output limit.</summary>
    private const int BatchSize = 60;

    private const string SystemPrompt =
        """
        You transliterate student names between Arabic and Latin script for a school roster.

        Rules:
        - Transliterate the SOUND of the name. Never translate its meaning.
        - Use the spelling an Egyptian school would use: محمد -> Mohamed, أحمد -> Ahmed,
          حسن -> Hassan, يوسف -> Youssef, عبد الرحمن -> Abdelrahman, منة الله -> Mennatallah.
        - Latin output: ASCII letters, spaces and hyphens only. No accents, digits or punctuation.
        - Arabic output: Arabic letters and spaces only. No diacritics, digits or punctuation.
        - Keep the same number of name parts as the source.
        - If you cannot transliterate an entry, omit it from the output entirely.

        Return ONLY this JSON, no prose:
        {"names":[{"index":0,"result":"Ahmed Hassan"}]}
        """;

    public async Task<IReadOnlyDictionary<int, string>> TransliterateAsync(
        IReadOnlyList<TransliterationItem> items, CancellationToken ct = default)
    {
        var results = new Dictionary<int, string>();
        if (items.Count == 0) return results;

        foreach (var batch in items.Chunk(BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var (index, name) in await TransliterateBatchAsync(batch, ct))
                results[index] = name;
        }

        // Anything the model skipped or returned unusable falls back to the deterministic table.
        // Only Arabic -> Latin: a letter-by-letter Latin -> Arabic renders unreadable names, and a
        // wrong Arabic name is worse than an explicit "please add it" on the review screen.
        foreach (var item in items)
        {
            if (results.ContainsKey(item.Index) || item.ToArabic) continue;
            if (ArabicToLatin(item.Source) is { Length: > 0 } fallback) results[item.Index] = fallback;
        }

        return results;
    }

    private async Task<IEnumerable<KeyValuePair<int, string>>> TransliterateBatchAsync(
        IReadOnlyList<TransliterationItem> batch, CancellationToken ct)
    {
        var lines = batch.Select(i =>
            $"{{\"index\":{i.Index},\"name\":{JsonSerializer.Serialize(i.Source)},\"to\":\"{(i.ToArabic ? "arabic" : "latin")}\"}}");

        var prompt = new AiPrompt(
            AiPromptKind.NameTransliterationJson,
            SystemPrompt,
            $"Transliterate each name into the requested script.\n[{string.Join(",", lines)}]",
            MaxTokens: 4000);

        try
        {
            var completion = await ai.CompleteAsync(prompt, ct);
            return Parse(completion.Text, batch);
        }
        catch (Exception ex)
        {
            // Transliteration is an assist, never a gate: a provider outage must not fail the
            // upload. Rows fall through to the deterministic table or to a per-row error.
            logger.LogWarning(ex, "Name transliteration failed for a batch of {Count}", batch.Count);
            return [];
        }
    }

    private IEnumerable<KeyValuePair<int, string>> Parse(
        string text, IReadOnlyList<TransliterationItem> batch)
    {
        var wanted = batch.ToDictionary(i => i.Index, i => i.ToArabic);
        var results = new List<KeyValuePair<int, string>>();

        JsonElement root;
        try
        {
            root = JsonDocument.Parse(ExtractJson(text)).RootElement;
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Transliteration response was not valid JSON");
            return results;
        }

        if (!root.TryGetProperty("names", out var names) || names.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var entry in names.EnumerateArray())
        {
            if (!entry.TryGetProperty("index", out var indexEl) || !indexEl.TryGetInt32(out var index)) continue;
            if (!entry.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.String) continue;
            if (!wanted.TryGetValue(index, out var toArabic)) continue; // not a name we asked about

            // The model is told the output alphabet; verify rather than trust, because a name in
            // the wrong script fails the create validator with a message that would make no sense.
            var value = Sanitize(resultEl.GetString() ?? string.Empty, toArabic);
            if (value.Length > 0) results.Add(new(index, value));
        }

        return results;
    }

    /// <summary>Keep only characters legal for the target script, then collapse whitespace, so the
    /// result satisfies StudentNameRules without a second round-trip.</summary>
    private static string Sanitize(string value, bool toArabic)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            var keep = toArabic
                ? ch is >= (char)0x0620 and <= (char)0x064A || ch is ' ' or '-' or '\''
                : char.IsAsciiLetter(ch) || ch is ' ' or '-' or '\'';
            if (keep) builder.Append(ch);
        }

        var cleaned = string.Join(' ',
            builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        // Both patterns require the first character to be a letter, and cap at 100.
        if (cleaned.Length == 0 || cleaned.Length > 100) return string.Empty;
        return char.IsLetter(cleaned[0]) ? cleaned : string.Empty;
    }

    /// <summary>Models wrap JSON in prose or a fenced block often enough to be worth handling.</summary>
    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }

    private static readonly Dictionary<char, string> ArabicLatin = new()
    {
        [(char)0x0627] = "a", [(char)0x0623] = "a", [(char)0x0625] = "e", [(char)0x0622] = "aa",
        [(char)0x0628] = "b", [(char)0x062A] = "t", [(char)0x062B] = "th", [(char)0x062C] = "g",
        [(char)0x062D] = "h", [(char)0x062E] = "kh", [(char)0x062F] = "d", [(char)0x0630] = "z",
        [(char)0x0631] = "r", [(char)0x0632] = "z", [(char)0x0633] = "s", [(char)0x0634] = "sh",
        [(char)0x0635] = "s", [(char)0x0636] = "d", [(char)0x0637] = "t", [(char)0x0638] = "z",
        [(char)0x0639] = "a", [(char)0x063A] = "gh", [(char)0x0641] = "f", [(char)0x0642] = "k",
        [(char)0x0643] = "k", [(char)0x0644] = "l", [(char)0x0645] = "m", [(char)0x0646] = "n",
        [(char)0x0647] = "h", [(char)0x0648] = "w", [(char)0x064A] = "y", [(char)0x0649] = "a",
        [(char)0x0629] = "a", [(char)0x0621] = "", [(char)0x0624] = "o", [(char)0x0626] = "e",
    };

    /// <summary>
    /// Deterministic Arabic → Latin, used only when the model is unavailable. The output is
    /// serviceable rather than idiomatic ("Mhmd" not "Mohamed"), which is why it is a fallback —
    /// but it keeps the import working offline and, because it always yields Latin characters,
    /// it also stops the auto-generated login email collapsing to the literal "student".
    /// </summary>
    public static string ArabicToLatin(string arabic)
    {
        var words = arabic.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var output = new List<string>(words.Length);

        foreach (var word in words)
        {
            var builder = new StringBuilder();
            foreach (var ch in word)
            {
                // Skip tashkeel/tatweel; they carry no consonant value.
                if (ch is >= (char)0x064B and <= (char)0x0652 or (char)0x0640) continue;
                if (ArabicLatin.TryGetValue(ch, out var latin)) builder.Append(latin);
            }

            if (builder.Length == 0) continue;
            output.Add(char.ToUpperInvariant(builder[0]) + builder.ToString()[1..]);
        }

        var result = string.Join(' ', output);
        return result.Length is 0 or > 100 ? string.Empty : result;
    }
}
