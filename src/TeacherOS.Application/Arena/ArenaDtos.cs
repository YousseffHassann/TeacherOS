using TeacherOS.Domain.Arena;

namespace TeacherOS.Application.Arena;

// ---------------------------------------------------------------------------
// Builder (teacher) side
// ---------------------------------------------------------------------------

public sealed record CreateArenaRequest(
    Guid CourseId,
    Guid? GroupId,
    string Title,
    int DefaultTimeLimitSeconds = 20);

public sealed record UpdateArenaRequest(
    Guid? GroupId,
    string Title,
    int DefaultTimeLimitSeconds);

public sealed record ArenaOptionPayload(string OptionText, bool IsCorrect);

public sealed record ArenaQuestionPayload(
    ArenaQuestionType QuestionType,
    string QuestionText,
    IReadOnlyList<ArenaOptionPayload> Options,
    int? TimeLimitSeconds = null,
    int Points = 1000,
    string? Explanation = null,
    /// <summary>The question's topic: an existing topic's id, or a name found or created
    /// under the course's subject (see <c>TopicRef</c>).</summary>
    Guid? TopicId = null,
    string? TopicName = null);

public sealed record ReplaceArenaQuestionsRequest(IReadOnlyList<ArenaQuestionPayload> Questions);

public sealed record ImportFromBankRequest(IReadOnlyList<Guid> QuestionIds);

public sealed record GenerateArenaQuestionsRequest(
    string Topic,
    int QuestionCount,
    string Difficulty,
    string Language);

public sealed record ArenaOptionDto(Guid Id, string OptionText, bool IsCorrect, int SortOrder);

public sealed record ArenaQuestionDto(
    Guid Id,
    int SortOrder,
    ArenaQuestionType QuestionType,
    string QuestionText,
    int? TimeLimitSeconds,
    int Points,
    string? Explanation,
    IReadOnlyList<ArenaOptionDto> Options,
    Guid? TopicId = null,
    string? TopicName = null);

/// <summary>Full builder view — includes correct flags, so teachers only.</summary>
public sealed record ArenaDto(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    Guid? GroupId,
    string? GroupName,
    string Title,
    string JoinCode,
    ArenaStatus Status,
    int DefaultTimeLimitSeconds,
    int CurrentQuestionIndex,
    int PlayerCount,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    IReadOnlyList<ArenaQuestionDto> Questions);

public sealed record ArenaListItemDto(
    Guid Id,
    string Title,
    string CourseTitle,
    string? GroupName,
    string JoinCode,
    ArenaStatus Status,
    int QuestionCount,
    int PlayerCount,
    DateTime CreatedAtUtc,
    DateTime? FinishedAtUtc);

// ---------------------------------------------------------------------------
// Live (pushed over the hub and returned by GET state)
// ---------------------------------------------------------------------------

/// <summary>A row of the leaderboard. Last* describe the most recent revealed question.</summary>
public sealed record ArenaPlayerDto(
    Guid Id,
    Guid StudentId,
    string Name,
    string? NameAr,
    int Score,
    int Rank,
    int CorrectCount,
    int AnsweredCount,
    int Streak,
    int? LastPoints,
    bool? LastCorrect,
    int? XpAwarded = null);

public sealed record ArenaLobbyDto(
    Guid ArenaId,
    string JoinCode,
    ArenaStatus Status,
    int PlayerCount,
    IReadOnlyList<ArenaPlayerDto> Players);

/// <summary>An option as students see it — never carries the correct flag.</summary>
public sealed record ArenaLiveOptionDto(Guid Id, string Text, int SortOrder);

public sealed record ArenaLiveQuestionDto(
    Guid ArenaId,
    Guid Id,
    int Index,
    int Total,
    ArenaQuestionType QuestionType,
    string Text,
    IReadOnlyList<ArenaLiveOptionDto> Options,
    int TimeLimitSeconds,
    int Points,
    DateTime StartedAtUtc,
    DateTime EndsAtUtc);

public sealed record ArenaAnswerCountDto(Guid ArenaId, Guid QuestionId, int Answered, int Players);

public sealed record ArenaOptionStatDto(Guid OptionId, string Text, bool IsCorrect, int Count);

public sealed record ArenaRevealDto(
    Guid ArenaId,
    Guid QuestionId,
    int Index,
    int Total,
    string Text,
    IReadOnlyList<Guid> CorrectOptionIds,
    string? Explanation,
    IReadOnlyList<ArenaOptionStatDto> Distribution,
    IReadOnlyList<ArenaPlayerDto> Leaderboard,
    bool IsLast);

public sealed record ArenaXpAwardDto(Guid StudentId, XpSource Source, int Points, string? Label);

public sealed record ArenaFinalDto(
    Guid ArenaId,
    string Title,
    int QuestionCount,
    IReadOnlyList<ArenaPlayerDto> Leaderboard,
    IReadOnlyList<ArenaXpAwardDto> Awards);

/// <summary>Everything a client needs to (re)draw its screen after a load or reconnect.
/// <paramref name="MyAnswered"/> is true when the caller already answered the question on screen.</summary>
public sealed record ArenaStateDto(
    Guid Id,
    string Title,
    string CourseTitle,
    string? GroupName,
    string JoinCode,
    ArenaStatus Status,
    int QuestionCount,
    int CurrentQuestionIndex,
    bool IsHost,
    ArenaPlayerDto? Me,
    bool MyAnswered,
    IReadOnlyList<ArenaPlayerDto> Players,
    ArenaLiveQuestionDto? Question,
    ArenaRevealDto? Reveal,
    ArenaFinalDto? Final,
    DateTime ServerTimeUtc);

public sealed record JoinArenaRequest(string Code);

public sealed record SubmitArenaAnswerRequest(Guid QuestionId, Guid OptionId);

public sealed record ArenaAnswerAckDto(bool Accepted, int Answered, int Players, string? Reason);

/// <summary>An unfinished game the student may walk into without typing a code.</summary>
public sealed record OpenArenaDto(
    Guid Id,
    string Title,
    string CourseTitle,
    string? GroupName,
    ArenaStatus Status,
    int PlayerCount,
    bool Joined);

// ---------------------------------------------------------------------------
// Results (teacher)
// ---------------------------------------------------------------------------

/// <summary><paramref name="AccuracyPercent"/> is correct ÷ players — the "did the class get it" number.</summary>
public sealed record ArenaQuestionResultDto(
    Guid Id,
    int SortOrder,
    string Text,
    int Answered,
    int Correct,
    decimal AccuracyPercent,
    int? FastestCorrectMs,
    IReadOnlyList<ArenaOptionStatDto> Distribution);

public sealed record ArenaResultsDto(
    Guid Id,
    string Title,
    string CourseTitle,
    string? GroupName,
    ArenaStatus Status,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    int PlayerCount,
    decimal? ClassAccuracyPercent,
    IReadOnlyList<ArenaQuestionResultDto> Questions,
    IReadOnlyList<ArenaPlayerDto> Leaderboard);

// ---------------------------------------------------------------------------
// XP league
// ---------------------------------------------------------------------------

public sealed record XpBadgeDto(string Code, int Count, DateTime FirstEarnedUtc);

public sealed record XpEventDto(XpSource Source, int Points, string? Label, Guid? ReferenceId, DateTime CreatedAtUtc);

public sealed record GroupRankDto(Guid GroupId, string GroupName, int Rank, int Members);

public sealed record ArenaHistoryItemDto(
    Guid ArenaId,
    string Title,
    DateTime? FinishedAtUtc,
    int Rank,
    int Players,
    int Score,
    int CorrectCount,
    int QuestionCount,
    int XpAwarded);

public sealed record StudentXpDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    int TotalXp,
    int Level,
    int LevelFloorXp,
    int NextLevelXp,
    int ArenasPlayed,
    int PodiumFinishes,
    IReadOnlyList<XpBadgeDto> Badges,
    IReadOnlyList<GroupRankDto> GroupRanks,
    IReadOnlyList<ArenaHistoryItemDto> History,
    IReadOnlyList<XpEventDto> Recent);

public sealed record LeaderboardEntryDto(
    Guid StudentId,
    string Name,
    string? NameAr,
    int Xp,
    int Level,
    int Rank,
    int ArenasPlayed,
    bool IsMe);

public sealed record GroupLeaderboardDto(
    Guid GroupId,
    string GroupName,
    string CourseTitle,
    IReadOnlyList<LeaderboardEntryDto> Entries);
