namespace TeacherOS.Application.Mastery;

/// <summary>How well a student knows a topic, weakest first.</summary>
public enum MasteryLevel
{
    Weak = 1,
    Shaky = 2,
    Solid = 3,
    Mastered = 4
}

/// <summary>Where a piece of mastery evidence came from.</summary>
public enum MasterySource
{
    Exam = 1,
    Assignment = 2,
    Arena = 3,
    Rematch = 4
}

/// <summary>
/// One graded answer counted toward a topic: the share of its points the student earned
/// (0–1), how much it counts (see <see cref="MasteryRules"/>) and when it happened.
/// </summary>
public readonly record struct MasteryEvidence(
    Guid TopicId, DateTime AtUtc, decimal Fraction, decimal Weight, MasterySource Source);

/// <summary>
/// The scoring rules of the mastery map, kept pure so they can be tested on their own.
///
/// A topic's score is the weighted average of the student's results on it, where newer
/// results count more: a result's weight halves every <see cref="HalfLifeDays"/> days. A
/// student who failed ratios in September and aces them in November therefore reads as
/// improving, not as average. The score is always worked out from the graded answers
/// themselves, never stored, so regrades and retagged questions apply at once.
/// </summary>
public static class MasteryRules
{
    public const double HalfLifeDays = 45;

    /// <summary>One exam question, whatever its points: a 5-point essay and a 1-point MCQ both
    /// say one thing about the topic.</summary>
    public const decimal ExamQuestionWeight = 1m;
    /// <summary>A whole assignment is a longer piece of work on its topic than one question.</summary>
    public const decimal AssignmentWeight = 2m;
    /// <summary>A timed one-tap answer in a game says less than a considered exam answer.</summary>
    public const decimal ArenaAnswerWeight = 0.5m;
    /// <summary>A Rematch practice answer: untimed and considered, but with instant feedback
    /// and questions the student chose to practise, so a little under an exam answer.</summary>
    public const decimal RematchAnswerWeight = 0.75m;

    public const decimal WeakBelow = 50m;
    public const decimal ShakyBelow = 70m;
    public const decimal SolidBelow = 85m;
    /// <summary>"Mastered" needs this many results; one lucky answer only reaches Solid.</summary>
    public const int MasteredMinEvidence = 3;

    /// <summary>How far back <see cref="Trend"/> looks.</summary>
    public static readonly TimeSpan TrendWindow = TimeSpan.FromDays(30);

    /// <summary>The topic score (0–100, one decimal) as of <paramref name="asOfUtc"/>, using only
    /// evidence from before then; null when there is none.</summary>
    public static decimal? Score(IEnumerable<MasteryEvidence> evidence, DateTime asOfUtc)
    {
        double weighted = 0, total = 0;
        foreach (var e in evidence)
        {
            if (e.AtUtc > asOfUtc || e.Weight <= 0) continue;
            var ageDays = (asOfUtc - e.AtUtc).TotalDays;
            var weight = (double)e.Weight * Math.Pow(0.5, ageDays / HalfLifeDays);
            weighted += weight * (double)Math.Clamp(e.Fraction, 0m, 1m);
            total += weight;
        }
        if (total <= 0) return null;
        return Math.Round((decimal)(weighted / total * 100), 1);
    }

    /// <summary>How much the score moved over the last <see cref="TrendWindow"/> (or <paramref name="window"/>), in points;
    /// null when there was no evidence before the window to compare with.</summary>
    public static decimal? Trend(IReadOnlyCollection<MasteryEvidence> evidence, DateTime nowUtc, TimeSpan? window = null)
    {
        var now = Score(evidence, nowUtc);
        var before = Score(evidence, nowUtc - (window ?? TrendWindow));
        return now is { } n && before is { } b ? n - b : null;
    }

    public static MasteryLevel Level(decimal score, int evidenceCount) => score switch
    {
        < WeakBelow => MasteryLevel.Weak,
        < ShakyBelow => MasteryLevel.Shaky,
        < SolidBelow => MasteryLevel.Solid,
        _ => evidenceCount >= MasteredMinEvidence ? MasteryLevel.Mastered : MasteryLevel.Solid
    };

    /// <summary>The share of the points earned, or null when the item carries no points.</summary>
    public static decimal? Fraction(decimal earned, decimal possible) =>
        possible <= 0 ? null : Math.Clamp(earned / possible, 0m, 1m);
}
