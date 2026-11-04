using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Domain.Assessments;

public class Exam : AuditableEntity, ITenantOwned, ISoftDeletable
{
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Null means the exam targets every group of the course.</summary>
    public Guid? GroupId { get; set; }
    /// <summary>When set, this exam is the lesson's quiz: students must pass it before the lessons that follow unlock.</summary>
    public Guid? LessonId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public DateTime? AvailableFromUtc { get; set; }
    public DateTime? AvailableToUtc { get; set; }
    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
    /// <summary>Minimum score percentage that counts as passing (drives the lesson gate).</summary>
    public decimal PassPercent { get; set; } = 50;
    public bool IsDeleted { get; set; }

    public Course? Course { get; set; }
    public Group? Group { get; set; }
    public Lesson? Lesson { get; set; }
    public ICollection<ExamQuestion> Questions { get; set; } = new List<ExamQuestion>();
    public ICollection<ExamAttempt> Attempts { get; set; } = new List<ExamAttempt>();

    /// <summary>
    /// Whether <paramref name="score"/> out of <paramref name="maxScore"/> reaches
    /// <paramref name="passPercent"/>. The lesson gate, retakes and answer review all use this
    /// so "passed" means one thing. An exam without points can never be passed.
    /// </summary>
    public static bool IsPassing(decimal passPercent, decimal? score, decimal maxScore) =>
        maxScore > 0 && (score ?? 0) * 100 >= passPercent * maxScore;

    /// <summary>
    /// The attempt whose answers the student may review, or null while review is closed.
    /// Review opens once the student's latest attempt is fully graded — never over one still
    /// in progress or awaiting grading. A lesson quiz must also be passed: a failed student
    /// meets the same questions again on the retake, so the answers stay hidden until then,
    /// and the review shows the attempt that passed. The portal's exam list and the review
    /// endpoint both ask here and <see cref="AnswersSealedUntil"/>, so the button and the door
    /// always agree.
    /// </summary>
    public static ExamAttempt? ReviewableAttempt(
        Guid? lessonId, decimal passPercent, decimal maxScore, IEnumerable<ExamAttempt> studentAttempts)
    {
        var newestFirst = studentAttempts.OrderByDescending(a => a.StartedAtUtc).ToList();
        if (newestFirst.FirstOrDefault() is not { Status: AttemptStatus.Graded } latest) return null;
        if (lessonId is null) return latest;

        return newestFirst
            .Where(a => a.Status == AttemptStatus.Graded && IsPassing(passPercent, a.TotalScore, maxScore))
            .OrderByDescending(a => a.TotalScore).ThenByDescending(a => a.SubmittedAtUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// When the exam's answers come out from under seal, or null if nothing holds them. They
    /// stay sealed while the exam can still be started, so a student who finished early cannot
    /// hand the key to classmates still inside the window. An exam with no closing time has
    /// nothing to wait for.
    /// </summary>
    public static DateTime? AnswersSealedUntil(DateTime? availableToUtc, DateTime nowUtc) =>
        availableToUtc is { } closes && nowUtc < closes ? closes : null;

    /// <summary>
    /// Whether moving the closing time to <paramref name="availableToUtc"/> extends the exam: it
    /// had a closing time, and the new one is later and still ahead — or gone altogether. Only an
    /// extension gives students whose time ran out (and, if the teacher says so, students who
    /// already submitted) another go; see <see cref="ExamAttempt.ReopenedAtUtc"/>.
    /// </summary>
    public bool IsExtendedBy(DateTime? availableToUtc, DateTime nowUtc) =>
        AvailableToUtc is { } closes &&
        (availableToUtc is not { } newCloses || (newCloses > closes && newCloses > nowUtc));
}

public enum QuestionType
{
    Mcq = 1,
    TrueFalse = 2,
    ShortAnswer = 3,
    Essay = 4,
    /// <summary>Rearrange: the options are the items and their SortOrder is the correct sequence;
    /// students get them shuffled. Scored per item in its right position.</summary>
    Ordering = 5,
    /// <summary>Numbered pins on the question's first image (a map, a cell, a circuit…); the
    /// student names what each pin points at. Scored per pin.</summary>
    Labeling = 6,
    /// <summary>The student sketches the answer (a graph, a structure, a route on the map);
    /// graded by the teacher like an essay.</summary>
    Drawing = 7
}

public class ExamQuestion : BaseEntity
{
    public Guid ExamId { get; set; }
    public QuestionType QuestionType { get; set; }
    public required string QuestionText { get; set; }
    public decimal Points { get; set; } = 1;
    public int SortOrder { get; set; }
    /// <summary>
    /// TrueFalse: "true"/"false". ShortAnswer: expected text (case-insensitive match).
    /// Essay: an optional model answer / marking guide — never shown to students during the
    /// exam, only in their answer review afterwards; when present it turns on AI grading for
    /// the question (see EssayGradingService).
    /// </summary>
    public string? CorrectAnswer { get; set; }
    public string? Explanation { get; set; }
    /// <summary>Labeling only: students type each pin's name instead of picking it from the
    /// word bank (typed names are matched leniently — see <c>AnswerMatcher</c>).</summary>
    public bool TypedLabels { get; set; }
    /// <summary>
    /// The curriculum topic this question tests; the mastery map credits its score there.
    /// Unlike the rest of the question it may change after students have answered: students
    /// never see it, so retagging only changes how their answers are counted.
    /// </summary>
    public Guid? TopicId { get; set; }

    /// <summary>An essay question the AI can grade: it carries a model answer to grade against.</summary>
    public bool HasModelAnswer =>
        QuestionType == QuestionType.Essay && !string.IsNullOrWhiteSpace(CorrectAnswer);

    public Exam? Exam { get; set; }
    public Topic? Topic { get; set; }
    public ICollection<ExamOption> Options { get; set; } = new List<ExamOption>();
    public ICollection<ExamQuestionImage> Images { get; set; } = new List<ExamQuestionImage>();
}

public class ExamOption : BaseEntity
{
    public Guid ExamQuestionId { get; set; }
    public required string OptionText { get; set; }
    public bool IsCorrect { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Labeling pins only: where the pin sits on the question's first image, as a
    /// percentage (0–100) of its width / height — so it lands on the same spot at any display
    /// size. Options without a position are the word bank's distractors.</summary>
    public decimal? PinX { get; set; }
    public decimal? PinY { get; set; }

    public bool IsPin => PinX is not null && PinY is not null;
}

/// <summary>
/// A figure snapshot on an exam question. The row is a copy (exam questions are frozen
/// snapshots of bank questions), but the underlying FILE on disk is shared with the bank
/// image it was copied from — file deletion is ref-counted by StoragePath.
/// </summary>
public class ExamQuestionImage : BaseEntity
{
    public Guid ExamQuestionId { get; set; }

    /// <summary>Storage-relative path returned by <c>IFileStorage.SaveAsync</c> — never a public URL.</summary>
    public required string StoragePath { get; set; }
    public string? Caption { get; set; }
    public int SortOrder { get; set; }

    public ExamQuestion? ExamQuestion { get; set; }
}

public enum AttemptStatus
{
    InProgress = 1,
    /// <summary>Submitted; objective questions auto-graded, subjective ones pending.</summary>
    Submitted = 2,
    /// <summary>Every answer has a score; the total is final.</summary>
    Graded = 3
}

public class ExamAttempt : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid ExamId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public AttemptStatus Status { get; set; } = AttemptStatus.InProgress;
    public decimal? TotalScore { get; set; }
    /// <summary>
    /// When the teacher's extension of the exam gave this student another go. Unsubmitted and
    /// out of time: the student's next visit restarts this attempt's clock. Submitted (only when
    /// the teacher granted retakes): the student may start one new attempt. Open while
    /// <see cref="IsReopened"/>; taking it up closes it.
    /// </summary>
    public DateTime? ReopenedAtUtc { get; set; }
    /// <summary>When a reopened attempt's clock restarted; null while it runs from <see cref="StartedAtUtc"/>.</summary>
    public DateTime? ResumedAtUtc { get; set; }

    public Exam? Exam { get; set; }
    public Student? Student { get; set; }
    public ICollection<ExamAnswer> Answers { get; set; } = new List<ExamAnswer>();

    /// <summary>Small grace window over the deadline so a slow network doesn't void an honest submit.</summary>
    public static readonly TimeSpan SubmitGrace = TimeSpan.FromMinutes(2);

    /// <summary>When this attempt's time started counting: at the start, or at its restart.</summary>
    public DateTime ClockStartedAtUtc => ResumedAtUtc ?? StartedAtUtc;

    /// <summary>When this attempt's time runs out: the exam's duration from when its clock
    /// started, cut short by the exam closing.</summary>
    public DateTime DeadlineUtc(int durationMinutes, DateTime? availableToUtc)
    {
        var byDuration = ClockStartedAtUtc.AddMinutes(durationMinutes);
        return availableToUtc is { } closes && closes < byDuration ? closes : byDuration;
    }

    /// <summary>Still in progress, but its time and the grace after it are gone: it can no longer be submitted.</summary>
    public bool HasTimedOut(int durationMinutes, DateTime? availableToUtc, DateTime nowUtc) =>
        Status == AttemptStatus.InProgress && nowUtc > DeadlineUtc(durationMinutes, availableToUtc) + SubmitGrace;

    /// <summary>
    /// The teacher's extension gave this attempt another go that has not been taken up yet. A
    /// restarted clock starts after the reopening and a retake is a newer attempt, so each
    /// extension is good for one more go. Running out of time on its own never reopens
    /// anything: abandoning an attempt to read the questions at leisure buys no extra time.
    /// </summary>
    public bool IsReopened => ReopenedAtUtc is { } reopened && reopened > ClockStartedAtUtc;

    /// <summary>
    /// Re-derives the total and the status from the answers after any of them is scored
    /// (teacher, AI or auto). Every grading path goes through here so "Graded" always means
    /// "every answer has points". The result says what the parents should hear about: the
    /// attempt just became final, or an already-final total was revised.
    /// </summary>
    public GradeChange RecomputeScore()
    {
        if (Status == AttemptStatus.InProgress) return GradeChange.None;
        var wasGraded = Status == AttemptStatus.Graded;
        var previousTotal = TotalScore;
        TotalScore = Answers.Sum(a => a.AwardedPoints ?? 0);
        Status = Answers.All(a => a.AwardedPoints is not null)
            ? AttemptStatus.Graded
            : AttemptStatus.Submitted;

        if (Status != AttemptStatus.Graded) return GradeChange.None;
        if (!wasGraded) return GradeChange.Finalized;
        return TotalScore != previousTotal ? GradeChange.Revised : GradeChange.None;
    }
}

/// <summary>What <see cref="ExamAttempt.RecomputeScore"/> did to the attempt's final grade.</summary>
public enum GradeChange
{
    /// <summary>Still pending, or a final score was re-saved unchanged — nothing to report.</summary>
    None = 0,
    /// <summary>This call scored the last pending answer; the total is final for the first time.</summary>
    Finalized = 1,
    /// <summary>The attempt was already final and its total changed.</summary>
    Revised = 2
}

/// <summary>Who produced an answer's current score.</summary>
public enum GradeSource
{
    /// <summary>Objective question scored at submission (MCQ, true/false, exact short answer).</summary>
    Auto = 1,
    /// <summary>Scored by the AI against the teacher's model answer; awaits the teacher's review.</summary>
    Ai = 2,
    /// <summary>Scored (or confirmed) by the teacher — final.</summary>
    Teacher = 3
}

public class ExamAnswer : BaseEntity
{
    public Guid ExamAttemptId { get; set; }
    public Guid ExamQuestionId { get; set; }
    public string? AnswerText { get; set; }
    public Guid? SelectedOptionId { get; set; }
    /// <summary>
    /// Structured answers, as JSON. Ordering: the option ids in the student's sequence.
    /// Labeling: pin option id → the name the student gave it. Drawing: the sketch scene
    /// (vector shapes, rendered by the client through bindings — never as raw markup).
    /// </summary>
    public string? AnswerData { get; set; }
    /// <summary>Null while a subjective answer awaits manual grading.</summary>
    public bool? IsCorrect { get; set; }
    public decimal? AwardedPoints { get; set; }
    public string? TeacherComment { get; set; }

    /// <summary>Who set <see cref="AwardedPoints"/>; null while the answer is unscored.
    /// <see cref="GradeSource.Ai"/> means the score still awaits the teacher's review.</summary>
    public GradeSource? GradedBy { get; set; }
    /// <summary>The AI's proposed score, kept even after the teacher overrides it.</summary>
    public decimal? AiSuggestedPoints { get; set; }
    /// <summary>The AI's short justification, shown to the teacher while reviewing.</summary>
    public string? AiFeedback { get; set; }
    public DateTime? AiGradedAtUtc { get; set; }
    public string? AiModelName { get; set; }

    /// <summary>An AI score the teacher has not confirmed or changed yet.</summary>
    public bool AwaitsTeacherReview => GradedBy == GradeSource.Ai;

    public ExamQuestion? Question { get; set; }
}
