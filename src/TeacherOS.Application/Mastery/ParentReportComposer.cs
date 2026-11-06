using System.Globalization;
using System.Text;

namespace TeacherOS.Application.Mastery;

/// <summary>What one student's weekly report is written from.</summary>
/// <param name="Topics">The student's topics with each trend measured over the last week.</param>
public sealed record ParentReportInput(
    string StudentName, string? StudentNameAr, string CenterName, string? CenterNameAr,
    IReadOnlyList<TopicMasteryDto> Topics,
    int RematchRounds, int RematchCorrect, int RematchQuestions,
    DateTime NowUtc);

public sealed record ComposedParentReport(string Title, string Message);

/// <summary>The topics a family hears about: strongest, most improved, and weakest first.</summary>
public sealed record ProgressHighlights(
    IReadOnlyList<TopicMasteryDto> Strong, IReadOnlyList<TopicMasteryDto> Improved, IReadOnlyList<TopicMasteryDto> NeedsPractice);

/// <summary>
/// Writes the weekly progress report parents receive: strong topics, what improved this week,
/// what needs practice, and the student's Rematch practice — a few short lines that read well
/// on WhatsApp. Pure, so the wording is tested on its own.
/// </summary>
public static class ParentReportComposer
{
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);
    /// <summary>A topic counts as improved this week when it rose at least this many points.</summary>
    public const decimal ImprovedBy = 5m;
    private const int PerLine = 2;

    /// <summary>Whether anything happened this week worth telling parents about.</summary>
    public static bool HasNews(ParentReportInput input) =>
        input.RematchRounds > 0 || input.Topics.Any(t => t.LastEvidenceUtc >= input.NowUtc - Week);

    /// <summary>The report's topic picks (also used by the parent portal, so both agree):
    /// Solid/Mastered strongest first, topics whose trend rose at least <see cref="ImprovedBy"/>,
    /// and Weak/Shaky weakest first — <paramref name="perGroup"/> of each.</summary>
    public static ProgressHighlights Highlights(IEnumerable<TopicMasteryDto> topics, int perGroup = PerLine)
    {
        var list = topics.ToList();
        return new ProgressHighlights(
            list.Where(t => t.Level is MasteryLevel.Mastered or MasteryLevel.Solid)
                .OrderByDescending(t => t.Score).ThenBy(t => t.TopicName).Take(perGroup).ToList(),
            list.Where(t => t.Trend >= ImprovedBy)
                .OrderByDescending(t => t.Trend).ThenBy(t => t.TopicName).Take(perGroup).ToList(),
            list.Where(t => t.Level is MasteryLevel.Weak or MasteryLevel.Shaky)
                .OrderBy(t => t.Score).ThenBy(t => t.TopicName).Take(perGroup).ToList());
    }

    public static ComposedParentReport Compose(ParentReportInput input, bool arabic)
    {
        var (strong, improved, needs) = Highlights(input.Topics);

        var name = arabic && !string.IsNullOrWhiteSpace(input.StudentNameAr) ? input.StudentNameAr!.Trim() : input.StudentName;
        var center = arabic && !string.IsNullOrWhiteSpace(input.CenterNameAr) ? input.CenterNameAr!.Trim() : input.CenterName;
        var sep = arabic ? "، " : ", ";
        var body = new StringBuilder();
        void Line(string text) => body.AppendLine(text);

        if (strong.Count > 0)
            Line((arabic ? "💪 نقاط القوة: " : "💪 Strong: ") + string.Join(sep, strong.Select(t => $"{t.TopicName} {Pct(t.Score)}")));
        if (improved.Count > 0)
            Line((arabic ? "📈 تحسّن هذا الأسبوع: " : "📈 Improved this week: ") + string.Join(sep, improved.Select(t => arabic
                ? $"{t.TopicName} من {Pct(t.Score - t.Trend!.Value)} إلى {Pct(t.Score)}"
                : $"{t.TopicName} {Pct(t.Score - t.Trend!.Value)} → {Pct(t.Score)}")));
        if (needs.Count > 0)
            Line((arabic ? "🎯 يحتاج تدريبًا: " : "🎯 Needs practice: ") + string.Join(sep, needs.Select(t => $"{t.TopicName} {Pct(t.Score)}")));
        else
            Line(arabic ? "✅ لا توجد موضوعات ضعيفة حاليًا. أحسنت!" : "✅ No weak topics right now. Great work!");

        if (input.RematchRounds > 0)
            Line(arabic
                ? $"🔁 جولات المراجعة: {input.RematchRounds} {(input.RematchRounds == 1 ? "جولة" : "جولات")}، {input.RematchCorrect} من {input.RematchQuestions} إجابة صحيحة"
                : $"🔁 Rematch practice: {input.RematchRounds} {(input.RematchRounds == 1 ? "round" : "rounds")}, {input.RematchCorrect}/{input.RematchQuestions} right");

        if (needs.Count > 0)
        {
            body.AppendLine();
            var focus = needs[0].TopicName;
            Line(input.RematchRounds > 0
                ? arabic ? $"💡 استمر: جولات مراجعة أخرى ستثبّت {focus}." : $"💡 Keep it up: a few more Rematch rounds will lock in {focus}."
                : arabic ? $"💡 نصيحة: جولة مراجعة مدتها 10 دقائق في بوابة الطالب تركّز على {focus}." : $"💡 Tip: a 10-minute Rematch round in the student portal works on {focus}.");
        }

        body.AppendLine();
        body.Append("— ").Append(center);

        var title = arabic ? $"📊 التقرير الأسبوعي: {name}" : $"📊 Weekly progress: {name}";
        return new ComposedParentReport(title, body.ToString().Replace("\r\n", "\n"));
    }

    private static string Pct(decimal score) =>
        Math.Round(score, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
}
