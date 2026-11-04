using TeacherOS.Domain.Arena;

namespace TeacherOS.Application.Arena;

/// <summary>
/// The scoring and progression rules of the Arena, kept pure so they are trivially
/// testable and so the student-facing numbers ("why did I get 730 points?") are explainable.
/// </summary>
public static class XpRules
{
    // --- In-game points ------------------------------------------------------

    /// <summary>Slowest correct answer still earns this share of the question's points.</summary>
    public const decimal MinSpeedShare = 0.5m;
    /// <summary>Each consecutive correct answer before this one adds this share as a bonus…</summary>
    public const decimal StreakBonusShare = 0.10m;
    /// <summary>…up to this many streak steps.</summary>
    public const int StreakBonusCap = 5;
    /// <summary>Answers landing this long after the deadline are still accepted (network slack).</summary>
    public static readonly TimeSpan AnswerGrace = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Kahoot-style points: full marks for an instant answer, sliding down to half marks at the
    /// deadline, plus 10% per streak step (capped) for staying hot. Wrong answers score zero.
    /// </summary>
    public static int QuestionPoints(bool isCorrect, int basePoints, int responseMs, int timeLimitSeconds, int streakBefore)
    {
        if (!isCorrect || basePoints <= 0) return 0;
        var limitMs = Math.Max(1, timeLimitSeconds) * 1000m;
        var remaining = Math.Clamp(1m - responseMs / limitMs, 0m, 1m);
        var speed = MinSpeedShare + (1m - MinSpeedShare) * remaining;
        var bonus = StreakBonusShare * Math.Clamp(streakBefore, 0, StreakBonusCap);
        return (int)Math.Round(basePoints * (speed + bonus), MidpointRounding.AwayFromZero);
    }

    // --- XP ledger -------------------------------------------------------------

    public const int PlayedXp = 50;
    public const int CorrectXp = 10;
    public const int ChampionXp = 150;
    public const int SecondXp = 100;
    public const int ThirdXp = 60;
    public const int PerfectXp = 100;
    public const int PerfectMinQuestions = 3;
    public const int StreakXp = 50;
    public const int StreakThreshold = 5;
    public const int FastestXp = 30;

    /// <summary>Finishing a Rematch practice round: a flat bonus plus a share per correct answer.</summary>
    public const int RematchXp = 20;
    public const int RematchCorrectXp = 5;
    /// <summary>Rounds that still earn XP in any 24 hours; practice beyond that is welcome but
    /// unpaid, so the league cannot be farmed by grinding easy rounds.</summary>
    public const int RematchXpRoundsPerDay = 3;

    public static int RematchPoints(int correct) => RematchXp + RematchCorrectXp * Math.Max(0, correct);

    /// <summary>Level 1 starts at 0 XP; each level needs quadratically more (100, 400, 900…).</summary>
    public static int Level(int totalXp) => totalXp <= 0 ? 1 : 1 + (int)Math.Floor(Math.Sqrt(totalXp / 100.0));
    public static int LevelFloor(int level) => (level - 1) * (level - 1) * 100;
    public static int NextLevelXp(int level) => level * level * 100;

    /// <summary>The XP events one player earns when a game finishes. Pure: no I/O, no clock.</summary>
    public static IReadOnlyList<(XpSource Source, int Points, string? Label)> AwardsFor(
        int rank, int answered, int correct, int questionCount, int bestStreak, int fastestCorrectCount, string arenaTitle)
    {
        var awards = new List<(XpSource, int, string?)>();
        if (answered <= 0) return awards; // a seat nobody used earns nothing

        awards.Add((XpSource.ArenaPlayed, PlayedXp, arenaTitle));
        if (correct > 0) awards.Add((XpSource.ArenaCorrect, CorrectXp * correct, $"{correct}/{questionCount}"));
        switch (rank)
        {
            case 1: awards.Add((XpSource.ArenaChampion, ChampionXp, arenaTitle)); break;
            case 2: awards.Add((XpSource.ArenaPodium, SecondXp, "#2")); break;
            case 3: awards.Add((XpSource.ArenaPodium, ThirdXp, "#3")); break;
        }
        if (questionCount >= PerfectMinQuestions && correct == questionCount)
            awards.Add((XpSource.ArenaPerfect, PerfectXp, $"{correct}/{questionCount}"));
        if (bestStreak >= StreakThreshold)
            awards.Add((XpSource.ArenaStreak, StreakXp, $"×{bestStreak}"));
        if (fastestCorrectCount > 0)
            awards.Add((XpSource.ArenaFastest, FastestXp, $"×{fastestCorrectCount}"));
        return awards;
    }

    /// <summary>Badge codes the SPA translates; derived from the ledger, never stored.</summary>
    public static IReadOnlyList<XpBadgeDto> Badges(IReadOnlyCollection<(XpSource Source, DateTime AtUtc)> events)
    {
        var badges = new List<XpBadgeDto>();
        void Add(string code, XpSource source, int minCount)
        {
            var matching = events.Where(e => e.Source == source).OrderBy(e => e.AtUtc).ToList();
            if (matching.Count >= minCount)
                badges.Add(new XpBadgeDto(code, matching.Count, matching[minCount - 1].AtUtc));
        }
        Add("rookie", XpSource.ArenaPlayed, 1);
        Add("veteran", XpSource.ArenaPlayed, 10);
        Add("podium", XpSource.ArenaPodium, 1);
        Add("champion", XpSource.ArenaChampion, 1);
        Add("perfect", XpSource.ArenaPerfect, 1);
        Add("on_fire", XpSource.ArenaStreak, 1);
        Add("lightning", XpSource.ArenaFastest, 1);
        Add("practice", XpSource.RematchCompleted, 5);
        return badges;
    }
}
