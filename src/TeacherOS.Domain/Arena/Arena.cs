using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Arena;

/// <summary>Lifecycle of a live game. The host drives every transition; students only answer.</summary>
public enum ArenaStatus
{
    /// <summary>Being built — questions can still change, nobody can join.</summary>
    Draft = 1,
    /// <summary>Join code is live; players are gathering on the projector screen.</summary>
    Lobby = 2,
    /// <summary>A question is on screen and the clock is running.</summary>
    Question = 3,
    /// <summary>The answer and the leaderboard are on screen, waiting for the host.</summary>
    Reveal = 4,
    /// <summary>Podium shown, XP awarded, parents notified. Terminal.</summary>
    Finished = 5
}

/// <summary>Only formats that can be answered with one tap on a phone in a few seconds.</summary>
public enum ArenaQuestionType
{
    Mcq = 1,
    TrueFalse = 2
}

/// <summary>
/// A live, host-driven quiz game played in the classroom: the teacher projects the
/// question, students answer on their phones against the clock, and every round ends
/// with a leaderboard. Finishing a game turns scores into persistent XP (see
/// <see cref="StudentXpEvent"/>), so a good round in class is felt in the portal for months.
/// </summary>
public class Arena : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Null means every group of the course may join.</summary>
    public Guid? GroupId { get; set; }
    public required string Title { get; set; }
    /// <summary>Six digits students type to join. Unique among the tenant's unfinished games.</summary>
    public required string JoinCode { get; set; }
    public ArenaStatus Status { get; set; } = ArenaStatus.Draft;
    /// <summary>Seconds per question unless a question overrides it.</summary>
    public int DefaultTimeLimitSeconds { get; set; } = 20;
    /// <summary>-1 until the first question is shown.</summary>
    public int CurrentQuestionIndex { get; set; } = -1;
    public DateTime? QuestionStartedAtUtc { get; set; }
    public DateTime? QuestionEndsAtUtc { get; set; }
    /// <summary>The staff user who runs the game (the projector screen).</summary>
    public Guid HostUserId { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public Group? Group { get; set; }
    public ICollection<ArenaQuestion> Questions { get; set; } = new List<ArenaQuestion>();
    public ICollection<ArenaPlayer> Players { get; set; } = new List<ArenaPlayer>();
}

public class ArenaQuestion : BaseEntity
{
    public Guid ArenaId { get; set; }
    public int SortOrder { get; set; }
    public ArenaQuestionType QuestionType { get; set; }
    public required string QuestionText { get; set; }
    /// <summary>Null falls back to the arena default.</summary>
    public int? TimeLimitSeconds { get; set; }
    /// <summary>Maximum points for an instant correct answer; speed scales it down.</summary>
    public int Points { get; set; } = 1000;
    public string? Explanation { get; set; }
    /// <summary>The curriculum topic this question tests (see <c>ExamQuestion.TopicId</c>).
    /// Stays editable after the game, since it only changes how answers are counted.</summary>
    public Guid? TopicId { get; set; }

    public Arena? Arena { get; set; }
    public Topic? Topic { get; set; }
    public ICollection<ArenaOption> Options { get; set; } = new List<ArenaOption>();
}

public class ArenaOption : BaseEntity
{
    public Guid ArenaQuestionId { get; set; }
    public required string OptionText { get; set; }
    public bool IsCorrect { get; set; }
    public int SortOrder { get; set; }

    public ArenaQuestion? Question { get; set; }
}

/// <summary>One student's seat in one game. Score/streak are updated as answers land.</summary>
public class ArenaPlayer : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid ArenaId { get; set; }
    public Guid StudentId { get; set; }
    /// <summary>Snapshot of the student's names at join time, so the leaderboard needs no joins.</summary>
    public required string Name { get; set; }
    public string? NameAr { get; set; }
    public DateTime JoinedAtUtc { get; set; }
    public int Score { get; set; }
    public int CorrectCount { get; set; }
    public int AnsweredCount { get; set; }
    public int CurrentStreak { get; set; }
    public int BestStreak { get; set; }
    /// <summary>Set once when the game finishes; null while it is running.</summary>
    public int? FinalRank { get; set; }
    /// <summary>Total XP this game granted the student (sum of its XP events).</summary>
    public int XpAwarded { get; set; }

    public Arena? Arena { get; set; }
    public Student? Student { get; set; }
    public ICollection<ArenaAnswer> Answers { get; set; } = new List<ArenaAnswer>();
}

public class ArenaAnswer : BaseEntity
{
    public Guid ArenaPlayerId { get; set; }
    public Guid ArenaQuestionId { get; set; }
    public Guid SelectedOptionId { get; set; }
    public DateTime AnsweredAtUtc { get; set; }
    /// <summary>Milliseconds between the question going live and this answer.</summary>
    public int ResponseMs { get; set; }
    public bool IsCorrect { get; set; }
    public int PointsAwarded { get; set; }

    public ArenaPlayer? Player { get; set; }
    public ArenaQuestion? Question { get; set; }
}

/// <summary>Why XP was granted. Badges are derived from these, so new sources are cheap to add.</summary>
public enum XpSource
{
    /// <summary>Finished a game (answered at least one question).</summary>
    ArenaPlayed = 1,
    /// <summary>Per correct answer in a game (one event per game, points = 10 × correct).</summary>
    ArenaCorrect = 2,
    /// <summary>Second or third place.</summary>
    ArenaPodium = 3,
    /// <summary>First place.</summary>
    ArenaChampion = 4,
    /// <summary>Every question right (games of three or more questions).</summary>
    ArenaPerfect = 5,
    /// <summary>A streak of five or more correct answers in a row.</summary>
    ArenaStreak = 6,
    /// <summary>Fastest correct answer of the room on at least one question.</summary>
    ArenaFastest = 7,
    /// <summary>Finished a Rematch practice round (points = a flat bonus plus a share per correct answer).</summary>
    RematchCompleted = 8
}

/// <summary>
/// Append-only XP ledger. A student's total, level, badges and league position are all
/// computed from these rows — there is no stored total to drift out of sync.
/// </summary>
public class StudentXpEvent : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public XpSource Source { get; set; }
    public int Points { get; set; }
    /// <summary>The arena (or, later, exam/assignment) that produced the event.</summary>
    public Guid? ReferenceId { get; set; }
    /// <summary>Short human detail, e.g. "7/10" for ArenaCorrect or the game title.</summary>
    public string? Label { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Student? Student { get; set; }
}
