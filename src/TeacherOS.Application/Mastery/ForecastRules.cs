namespace TeacherOS.Application.Mastery;

public enum ForecastConfidence
{
    Low = 1,
    Medium = 2,
    High = 3
}

/// <summary>Where the forecast lands against the exam's pass mark.</summary>
public enum ForecastOutlook
{
    /// <summary>Below the pass mark.</summary>
    AtRisk = 1,
    /// <summary>At or just above the pass mark (within <see cref="ForecastRules.OnTrackMargin"/>).</summary>
    Borderline = 2,
    OnTrack = 3
}

/// <summary>An exam question as the forecast sees it: its topic (null = untagged) and points.</summary>
public readonly record struct ForecastQuestion(Guid? TopicId, decimal Points);

/// <summary>How a student stood on a topic at the forecast moment.</summary>
public readonly record struct TopicStanding(decimal Score, int EvidenceCount);

/// <param name="PointsAtStake">Exam points the student is expected to lose on this topic:
/// what reviewing it could win back.</param>
public sealed record ForecastReviewTopic(Guid TopicId, decimal Score, decimal PointsAtStake);

/// <param name="PredictedPercent">Expected score on the questions the forecast covers; null when
/// it covers none (no tagged question on a topic the student has results on).</param>
/// <param name="Coverage">Share (0–1) of the exam's points the prediction is based on.</param>
/// <param name="UnpractisedTopics">Exam topics the student has no results on yet.</param>
public sealed record StudentForecast(
    decimal? PredictedPercent, decimal Coverage, ForecastConfidence Confidence, ForecastOutlook? Outlook,
    IReadOnlyList<ForecastReviewTopic> Review, IReadOnlyList<Guid> UnpractisedTopics);

/// <summary>
/// The before-exam forecast, kept pure. A question is expected to earn its points times the
/// student's mastery of its topic, so the forecast is the mastery map read through the exam's
/// own mix of topics and points. Untagged questions and topics the student has no results on
/// are left out and lower the coverage instead of being guessed.
/// </summary>
public static class ForecastRules
{
    public const decimal OnTrackMargin = 10m;
    public const int MaxReviewTopics = 3;
    /// <summary>A topic this strong is not worth reviewing before the exam.</summary>
    public const decimal ReviewBelow = 85m;
    public const decimal HighCoverage = 0.8m;
    public const decimal MediumCoverage = 0.5m;
    public const int HighConfidenceEvidence = 3;

    public static StudentForecast Forecast(
        IReadOnlyList<ForecastQuestion> questions, IReadOnlyDictionary<Guid, TopicStanding> standings, decimal passPercent)
    {
        var scored = questions.Where(q => q.Points > 0).ToList();
        var total = scored.Sum(q => q.Points);
        var covered = scored.Where(q => q.TopicId is { } t && standings.ContainsKey(t)).ToList();
        var coveredPoints = covered.Sum(q => q.Points);

        decimal? predicted = coveredPoints > 0
            ? Math.Round(covered.Sum(q => q.Points * standings[q.TopicId!.Value].Score) / coveredPoints, 1)
            : null;
        var coverage = total > 0 ? Math.Round(coveredPoints / total, 3) : 0m;

        var coveredTopics = covered.Select(q => q.TopicId!.Value).Distinct().ToList();
        var confidence = predicted is null ? ForecastConfidence.Low
            : coverage >= HighCoverage && coveredTopics.All(t => standings[t].EvidenceCount >= HighConfidenceEvidence) ? ForecastConfidence.High
            : coverage >= MediumCoverage ? ForecastConfidence.Medium
            : ForecastConfidence.Low;

        ForecastOutlook? outlook = predicted switch
        {
            null => null,
            { } p when p >= passPercent + OnTrackMargin => ForecastOutlook.OnTrack,
            { } p when p >= passPercent => ForecastOutlook.Borderline,
            _ => ForecastOutlook.AtRisk
        };

        var review = covered
            .GroupBy(q => q.TopicId!.Value)
            .Select(g => new ForecastReviewTopic(
                g.Key, standings[g.Key].Score,
                Math.Round(g.Sum(q => q.Points) * (100 - standings[g.Key].Score) / 100, 1)))
            .Where(r => r.Score < ReviewBelow && r.PointsAtStake > 0)
            .OrderByDescending(r => r.PointsAtStake).ThenBy(r => r.Score)
            .Take(MaxReviewTopics)
            .ToList();

        var unpractised = scored
            .Where(q => q.TopicId is { } t && !standings.ContainsKey(t))
            .Select(q => q.TopicId!.Value)
            .Distinct()
            .ToList();

        return new StudentForecast(predicted, coverage, confidence, outlook, review, unpractised);
    }

    /// <summary>A student's standing on each topic as of <paramref name="asOfUtc"/>, from the
    /// evidence before then only — so a past exam can be forecast as it would have been.</summary>
    public static Dictionary<Guid, TopicStanding> Standings(IEnumerable<MasteryEvidence> evidence, DateTime asOfUtc) =>
        evidence
            .Where(e => e.AtUtc < asOfUtc)
            .GroupBy(e => e.TopicId)
            .Select(g => (g.Key, Score: MasteryRules.Score(g, asOfUtc), Count: g.Count()))
            .Where(x => x.Score is not null)
            .ToDictionary(x => x.Key, x => new TopicStanding(x.Score!.Value, x.Count));
}
