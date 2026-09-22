using System.Globalization;
using System.Text;
using System.Text.Json;
using TeacherOS.Domain.Assessments;

namespace TeacherOS.Application.Assessments;

/// <summary>
/// Text matching for typed answers. Auto-grading compares what a student typed with what the
/// teacher expected, so differences that carry no meaning must not cost marks.
/// </summary>
public static class AnswerMatcher
{
    /// <summary>
    /// Short answers: case-insensitive, whitespace runs collapse, and the <c>$…$</c> delimiters
    /// the formula editor wraps around math are ignored — inside a formula spacing is dropped
    /// altogether, so <c>$x^2 + 1$</c> equals <c>x^2+1</c>. Spelling is NOT folded: a language
    /// teacher may be testing exactly that.
    /// </summary>
    public static bool Matches(string? expected, string? given)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(given)) return false;
        var isMath = expected.Contains('$') || given.Contains('$');
        return string.Equals(Clean(expected, isMath), Clean(given, isMath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Names of places and parts (Labeling pins): on top of <see cref="Matches"/>, Arabic
    /// spelling variants that every keyboard mixes up are folded — hamza seats on alef, taa
    /// marbuta/haa, alef maqsura/yaa, tatweel, diacritics — and Eastern digits read as Western.
    /// "القاهره" is still Cairo.
    /// </summary>
    public static bool LabelMatches(string? expected, string? given)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(given)) return false;
        return string.Equals(
            FoldArabic(Clean(expected, false)), FoldArabic(Clean(given, false)),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string Clean(string text, bool dropAllWhitespace)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text.Trim())
        {
            if (ch == '$') continue;
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = !dropAllWhitespace;
                continue;
            }
            if (pendingSpace && builder.Length > 0) builder.Append(' ');
            pendingSpace = false;
            builder.Append(ch);
        }
        return builder.ToString();
    }

    private static string FoldArabic(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            // Diacritics (tashkeel, superscript alef) and tatweel carry no identity.
            if (ch == '\u0640' || ch == '\u0670' ||
                CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            builder.Append(ch switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' or 'ئ' => 'ي',
                'ؤ' => 'و',
                'ة' => 'ه',
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')), // Arabic-Indic digits ٠–٩
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')), // Persian digits ۰–۹
                _ => ch
            });
        }
        return builder.ToString();
    }
}

/// <summary>
/// Grading and storage shape of the structured question types (Ordering, Labeling, Drawing).
/// Each grader returns the score plus the canonical JSON kept in <see cref="ExamAnswer.AnswerData"/>.
/// Both objective kinds give partial credit: a share of the points per item that is right.
/// </summary>
public static class StructuredAnswers
{
    /// <summary>Upper bound on a stored sketch. The drawing pad stops well below this, so only
    /// a tampered client can reach it.</summary>
    public const int MaxSketchLength = 400_000;
    private const int MaxSketchShapes = 3000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Graded(bool IsCorrect, decimal Points, string? Data);

    /// <summary>One share of the points per item sitting in its correct position. Items are
    /// compared by text, so two identical items are interchangeable.</summary>
    public static Graded GradeOrdering(ExamQuestion question, IReadOnlyList<Guid>? orderedOptionIds)
    {
        var correct = question.Options.OrderBy(o => o.SortOrder).ToList();
        var byId = correct.ToDictionary(o => o.Id);
        var given = (orderedOptionIds ?? []).Where(byId.ContainsKey).Distinct().ToList();

        var right = 0;
        for (var i = 0; i < correct.Count && i < given.Count; i++)
        {
            if (string.Equals(byId[given[i]].OptionText, correct[i].OptionText, StringComparison.Ordinal))
                right++;
        }
        return new Graded(
            correct.Count > 0 && right == correct.Count,
            Share(question.Points, right, correct.Count),
            JsonSerializer.Serialize(given, Json));
    }

    /// <summary>One share of the points per pin named correctly.</summary>
    public static Graded GradeLabeling(ExamQuestion question, IReadOnlyDictionary<Guid, string>? pinLabels)
    {
        var pins = question.Options.Where(o => o.IsPin).ToList();
        var given = new Dictionary<Guid, string>();
        var right = 0;
        foreach (var pin in pins)
        {
            if (pinLabels is null || !pinLabels.TryGetValue(pin.Id, out var label) || string.IsNullOrWhiteSpace(label))
                continue;
            label = label.Trim();
            given[pin.Id] = label.Length <= 1000 ? label : label[..1000];
            if (AnswerMatcher.LabelMatches(pin.OptionText, label)) right++;
        }
        return new Graded(
            pins.Count > 0 && right == pins.Count,
            Share(question.Points, right, pins.Count),
            JsonSerializer.Serialize(given, Json));
    }

    /// <summary>
    /// The answer key of an Ordering / Labeling question, each line marked against what the
    /// student stored — with the same comparisons the graders above used. Null for other kinds.
    /// </summary>
    public static IReadOnlyList<ReviewOptionDto>? ReviewRows(ExamQuestion question, string? answerData)
    {
        switch (question.QuestionType)
        {
            case QuestionType.Ordering:
                var correct = question.Options.OrderBy(o => o.SortOrder).ToList();
                var byId = correct.ToDictionary(o => o.Id);
                var given = (Read<List<Guid>>(answerData) ?? []).Where(byId.ContainsKey).ToList();
                return correct.Select((item, i) =>
                {
                    var placed = i < given.Count ? byId[given[i]].OptionText : null;
                    return new ReviewOptionDto(item.Id, item.OptionText, item.SortOrder, null, null,
                        placed, string.Equals(placed, item.OptionText, StringComparison.Ordinal));
                }).ToList();

            case QuestionType.Labeling:
                var labels = Read<Dictionary<Guid, string>>(answerData) ?? [];
                // A Labeling question's distractors are not part of its key.
                return question.Options.Where(o => o.IsPin).OrderBy(o => o.SortOrder).Select(pin =>
                {
                    var label = labels.GetValueOrDefault(pin.Id);
                    return new ReviewOptionDto(pin.Id, pin.OptionText, pin.SortOrder, pin.PinX, pin.PinY,
                        label, AnswerMatcher.LabelMatches(pin.OptionText, label));
                }).ToList();

            default:
                return null;
        }
    }

    private static T? Read<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A sketch the review screens can render: a JSON object with a bounded
    /// <c>shapes</c> array. Anything else is treated as "drew nothing".</summary>
    public static bool IsValidSketch(string? sketch)
    {
        if (string.IsNullOrWhiteSpace(sketch) || sketch.Length > MaxSketchLength) return false;
        try
        {
            using var document = JsonDocument.Parse(sketch, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("shapes", out var shapes)
                && shapes.ValueKind == JsonValueKind.Array
                && shapes.GetArrayLength() is > 0 and <= MaxSketchShapes;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static decimal Share(decimal points, int right, int total) =>
        total == 0 ? 0 : Math.Round(points * right / total, 2, MidpointRounding.AwayFromZero);
}
