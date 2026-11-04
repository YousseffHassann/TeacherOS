using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Practice;

/// <summary>A course on the student's Rematch page.</summary>
/// <param name="FocusTopics">What a new round would practise, weakest first; empty when
/// there is nothing to practise yet (no topic results, or everything mastered).</param>
/// <param name="EarnsXp">Whether finishing a round now still earns XP (see <see cref="XpRules.RematchXpRoundsPerDay"/>).</param>
public sealed record RematchCourseDto(
    Guid CourseId, string CourseTitle, IReadOnlyList<string> FocusTopics,
    Guid? OpenSetId, int OpenAnswered, int OpenTotal, bool EarnsXp);

public sealed record RematchHistoryItemDto(
    Guid SetId, Guid CourseId, string CourseTitle, DateTime CompletedAtUtc,
    int CorrectCount, int QuestionCount, int XpAwarded, IReadOnlyList<string> Topics);

public sealed record MyRematchDto(IReadOnlyList<RematchCourseDto> Courses, IReadOnlyList<RematchHistoryItemDto> Recent);

/// <summary>An option as the student sees it — the correct flag only comes back on answered questions.</summary>
public sealed record RematchOptionDto(Guid Id, string Text);

/// <param name="CorrectOptionId">MCQ, once answered.</param>
/// <param name="CorrectAnswer">TrueFalse / ShortAnswer, once answered.</param>
public sealed record RematchQuestionDto(
    Guid Id, int SortOrder, RematchQuestionType QuestionType, string QuestionText, string TopicName,
    IReadOnlyList<RematchOptionDto> Options, bool Answered, bool? IsCorrect,
    Guid? SelectedOptionId, string? AnswerText, Guid? CorrectOptionId, string? CorrectAnswer, string? Explanation);

public sealed record RematchSetDto(
    Guid Id, Guid CourseId, string CourseTitle, RematchStatus Status,
    int QuestionCount, int AnsweredCount, int CorrectCount, int XpAwarded,
    DateTime CreatedAtUtc, DateTime? CompletedAtUtc, IReadOnlyList<RematchQuestionDto> Questions);

public sealed record StartRematchRequest(Guid CourseId);

/// <summary>MCQ sends <paramref name="SelectedOptionId"/>; TrueFalse sends "true"/"false" and
/// ShortAnswer the typed answer in <paramref name="AnswerText"/>.</summary>
public sealed record AnswerRematchRequest(Guid QuestionId, Guid? SelectedOptionId, string? AnswerText);

public interface IRematchService
{
    /// <summary>Student: every enrolled course with what a round would practise, plus recent rounds.</summary>
    Task<MyRematchDto> GetMineAsync(CancellationToken ct = default);
    /// <summary>Student: the open round for the course, or a new one built from their weakest topics.</summary>
    Task<RematchSetDto> StartAsync(StartRematchRequest request, CancellationToken ct = default);
    /// <summary>Student: one of their own rounds.</summary>
    Task<RematchSetDto> GetAsync(Guid setId, CancellationToken ct = default);
    /// <summary>Student: answers one question (once); the last answer finishes the round and awards XP.</summary>
    Task<RematchSetDto> AnswerAsync(Guid setId, AnswerRematchRequest request, CancellationToken ct = default);
    /// <summary>Staff: a student's recent finished rounds.</summary>
    Task<IReadOnlyList<RematchHistoryItemDto>> GetStudentHistoryAsync(Guid studentId, Guid? courseId, CancellationToken ct = default);
}

/// <summary>
/// Rematch: short practice rounds aimed at each student's weakest topics. A round copies
/// approved bank questions that can be graded on the spot, leaves out any question an exam
/// of the course still to come (or still open) is using, and skips questions the student
/// recently got right. Feedback is instant; answers count toward the mastery map, and
/// finishing a round earns Arena XP.
/// </summary>
public sealed class RematchService(
    IRepository<RematchSet> sets,
    IRepository<Question> bankQuestions,
    IRepository<Exam> exams,
    IRepository<Course> courses,
    IRepository<Topic> topics,
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    IRepository<StudentXpEvent> xpEvents,
    IMasteryService mastery,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock) : IRematchService
{
    private const int MaxAnswerLength = 2000;
    private const int HistorySize = 10;

    public async Task<MyRematchDto> GetMineAsync(CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var myCourses = await EnrolledCoursesAsync(student.Id, ct);
        var earnsXp = await EarnsXpAsync(student.Id, ct);

        var open = await sets.Query()
            .Where(s => s.StudentId == student.Id && s.Status == RematchStatus.Open)
            .Select(s => new { s.Id, s.CourseId, s.AnsweredCount, s.QuestionCount })
            .ToListAsync(ct);

        var rows = new List<RematchCourseDto>();
        foreach (var course in myCourses)
        {
            var map = await mastery.GetStudentAsync(student.Id, course.Id, ct);
            var focus = RematchRules.FocusTopics(map.Topics).Select(t => t.TopicName).ToList();
            var openSet = open.FirstOrDefault(s => s.CourseId == course.Id);
            rows.Add(new RematchCourseDto(
                course.Id, course.Title, focus, openSet?.Id, openSet?.AnsweredCount ?? 0, openSet?.QuestionCount ?? 0, earnsXp));
        }

        return new MyRematchDto(rows, await HistoryAsync(student.Id, null, ct));
    }

    public async Task<RematchSetDto> StartAsync(StartRematchRequest request, CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var course = (await EnrolledCoursesAsync(student.Id, ct)).FirstOrDefault(c => c.Id == request.CourseId)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "You are not enrolled in this course.", "أنت غير مسجل في هذا الكورس."));

        var existing = await sets.Query()
            .FirstOrDefaultAsync(s => s.StudentId == student.Id && s.CourseId == course.Id && s.Status == RematchStatus.Open, ct);
        if (existing is not null) return await GetAsync(existing.Id, ct);

        var map = await mastery.GetStudentAsync(student.Id, course.Id, ct);
        var focus = RematchRules.FocusTopics(map.Topics);
        if (focus.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "Nothing to practise yet — your results on this course's topics will unlock Rematch.",
                "لا يوجد ما تتدرب عليه بعد — ستفتح نتائجك في موضوعات هذا الكورس جولات المراجعة."));

        var picked = await PickQuestionsAsync(student.Id, course, focus, ct);
        if (picked.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "There are no practice questions for your weak topics yet. Ask your teacher to add some to the question bank.",
                "لا توجد بعد أسئلة تدريب لموضوعاتك الأضعف. اطلب من مدرسك إضافة أسئلة إلى بنك الأسئلة."));

        var set = new RematchSet
        {
            TenantId = course.TenantId,
            StudentId = student.Id,
            CourseId = course.Id,
            CreatedAtUtc = clock.UtcNow,
            QuestionCount = picked.Count
        };
        var order = 0;
        foreach (var (bank, format) in picked)
        {
            var question = new RematchQuestion
            {
                RematchSetId = set.Id,
                BankQuestionId = bank.Id,
                TopicId = bank.TopicId!.Value,
                SortOrder = order++,
                QuestionType = format,
                QuestionText = bank.QuestionText,
                CorrectAnswer = format switch
                {
                    RematchQuestionType.TrueFalse => bank.CorrectAnswer!.Trim().ToLowerInvariant(),
                    RematchQuestionType.ShortAnswer => bank.CorrectAnswer!.Trim(),
                    _ => null
                },
                Explanation = bank.Explanation
            };
            if (format == RematchQuestionType.Mcq)
            {
                var optionOrder = 0;
                foreach (var choice in bank.Choices.OrderBy(_ => Random.Shared.Next()))
                    question.Options.Add(new RematchOption
                    {
                        RematchQuestionId = question.Id,
                        OptionText = choice.ChoiceText,
                        IsCorrect = choice.IsCorrect,
                        SortOrder = optionOrder++
                    });
            }
            set.Questions.Add(question);
        }

        await sets.AddAsync(set, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(set.Id, ct);
    }

    public async Task<RematchSetDto> GetAsync(Guid setId, CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var set = await LoadAsync(setId, ct);
        if (set.StudentId != student.Id) throw new NotFoundException(nameof(RematchSet), setId);
        return await ToDtoAsync(set, ct);
    }

    public async Task<RematchSetDto> AnswerAsync(Guid setId, AnswerRematchRequest request, CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var set = await LoadAsync(setId, ct);
        if (set.StudentId != student.Id) throw new NotFoundException(nameof(RematchSet), setId);
        if (set.Status != RematchStatus.Open)
            throw new ConflictException(ValidationMessages.L("This round is already finished.", "انتهت هذه الجولة بالفعل."));

        var question = set.Questions.FirstOrDefault(q => q.Id == request.QuestionId)
            ?? throw new NotFoundException(nameof(RematchQuestion), request.QuestionId);
        if (question.AnsweredAtUtc is not null)
            throw new ConflictException(ValidationMessages.L("You already answered this question.", "لقد أجبت عن هذا السؤال بالفعل."));

        Grade(question, request);
        var now = clock.UtcNow;
        question.AnsweredAtUtc = now;
        set.AnsweredCount = set.Questions.Count(q => q.AnsweredAtUtc is not null);
        set.CorrectCount = set.Questions.Count(q => q.IsCorrect == true);

        if (set.AnsweredCount >= set.QuestionCount)
        {
            set.Status = RematchStatus.Completed;
            set.CompletedAtUtc = now;
            if (await EarnsXpAsync(student.Id, ct))
            {
                set.XpAwarded = XpRules.RematchPoints(set.CorrectCount);
                await xpEvents.AddAsync(new StudentXpEvent
                {
                    TenantId = set.TenantId,
                    StudentId = student.Id,
                    Source = XpSource.RematchCompleted,
                    Points = set.XpAwarded,
                    ReferenceId = set.Id,
                    Label = $"{set.CorrectCount}/{set.QuestionCount}",
                    CreatedAtUtc = now
                }, ct);
            }
        }

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another answer on this round saved first (a double tap, a second tab).
            unitOfWork.DiscardChanges();
            throw new ConflictException(ValidationMessages.L(
                "This round changed in another window. Reload to continue.",
                "تغيّرت هذه الجولة في نافذة أخرى. أعد التحميل للمتابعة."));
        }
        return await ToDtoAsync(set, ct);
    }

    public async Task<IReadOnlyList<RematchHistoryItemDto>> GetStudentHistoryAsync(
        Guid studentId, Guid? courseId, CancellationToken ct = default)
    {
        if (!(currentUser.IsInRole(RoleNames.Teacher) || currentUser.IsInRole(RoleNames.CenterAdmin) ||
              currentUser.IsInRole(RoleNames.PlatformAdmin)))
            throw new ForbiddenAccessException();
        _ = await students.GetByIdAsync(studentId, ct) ?? throw new NotFoundException(nameof(Student), studentId);
        return await HistoryAsync(studentId, courseId, ct);
    }

    // -----------------------------------------------------------------------

    private static void Grade(RematchQuestion question, AnswerRematchRequest request)
    {
        switch (question.QuestionType)
        {
            case RematchQuestionType.Mcq:
                var option = question.Options.FirstOrDefault(o => o.Id == request.SelectedOptionId)
                    ?? throw new ConflictException(ValidationMessages.L("Pick one of the options.", "اختر أحد الخيارات."));
                question.SelectedOptionId = option.Id;
                question.IsCorrect = option.IsCorrect;
                break;
            case RematchQuestionType.TrueFalse:
                var value = request.AnswerText?.Trim().ToLowerInvariant();
                if (value is not ("true" or "false"))
                    throw new ConflictException(ValidationMessages.L("Answer true or false.", "أجب بصح أو خطأ."));
                question.AnswerText = value;
                question.IsCorrect = value == question.CorrectAnswer;
                break;
            default:
                var typed = request.AnswerText?.Trim();
                if (string.IsNullOrEmpty(typed))
                    throw new ConflictException(ValidationMessages.L("Type an answer first.", "اكتب إجابة أولًا."));
                if (typed.Length > MaxAnswerLength)
                    throw new ConflictException(ValidationMessages.L(
                        $"The answer must be at most {MaxAnswerLength} characters.",
                        $"يجب ألا تتجاوز الإجابة {MaxAnswerLength} حرف."));
                question.AnswerText = typed;
                question.IsCorrect = AnswerMatcher.Matches(question.CorrectAnswer, typed);
                break;
        }
    }

    /// <summary>Bank questions for the round: approved, on a focus topic of the course's
    /// subject, gradable on the spot, not in an exam still to come, not recently answered right.</summary>
    private async Task<List<(Question Bank, RematchQuestionType Format)>> PickQuestionsAsync(
        Guid studentId, Course course, IReadOnlyList<TopicMasteryDto> focus, CancellationToken ct)
    {
        var topicIds = focus.Select(t => t.TopicId).ToList();
        var candidates = await bankQuestions.Query()
            .Include(q => q.Choices)
            .Include(q => q.Images)
            .Where(q => q.SubjectId == course.SubjectId && q.ReviewStatus == QuestionReviewStatus.Approved
                        && q.TopicId != null && topicIds.Contains(q.TopicId.Value))
            .ToListAsync(ct);

        // Exam questions are copies of bank questions, so an exam that is still a draft, still
        // to come or still open would be leaked by practising its questions now.
        var now = clock.UtcNow;
        var examTexts = (await exams.Query()
                .Where(e => e.CourseId == course.Id && e.Status != AssessmentStatus.Closed
                            && (e.AvailableToUtc == null || e.AvailableToUtc > now))
                .SelectMany(e => e.Questions.Select(q => q.QuestionText))
                .ToListAsync(ct))
            .Select(t => t.Trim())
            .ToHashSet(StringComparer.Ordinal);

        var since = now - RematchRules.RecentlyRightWindow;
        var recentlyRight = (await sets.Query()
                .Where(s => s.StudentId == studentId)
                .SelectMany(s => s.Questions)
                .Where(q => q.IsCorrect == true && q.AnsweredAtUtc >= since && q.BankQuestionId != null)
                .Select(q => q.BankQuestionId!.Value)
                .ToListAsync(ct))
            .ToHashSet();

        var usable = candidates
            .Where(q => !recentlyRight.Contains(q.Id) && !examTexts.Contains(q.QuestionText.Trim()))
            .Select(q => (Bank: q, Format: RematchRules.FormatOf(q)))
            .Where(x => x.Format is not null)
            .Select(x => (x.Bank, Format: x.Format!.Value))
            .ToList();

        var perTopic = focus
            .Select(t => (IReadOnlyList<(Question, RematchQuestionType)>)usable
                .Where(x => x.Bank.TopicId == t.TopicId)
                .OrderBy(_ => Random.Shared.Next())
                .ToList())
            .ToList();
        return RematchRules.Interleave(perTopic, RematchRules.QuestionsPerRound);
    }

    /// <summary>Whether a round finished now still earns XP: fewer than the daily allowance of
    /// paid rounds in the last 24 hours.</summary>
    private async Task<bool> EarnsXpAsync(Guid studentId, CancellationToken ct)
    {
        var since = clock.UtcNow.AddDays(-1);
        var paid = await sets.Query()
            .CountAsync(s => s.StudentId == studentId && s.XpAwarded > 0 && s.CompletedAtUtc >= since, ct);
        return paid < XpRules.RematchXpRoundsPerDay;
    }

    private async Task<List<Course>> EnrolledCoursesAsync(Guid studentId, CancellationToken ct)
    {
        var courseIds = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => e.Group!.CourseId)
            .Distinct()
            .ToListAsync(ct);
        return await courses.Query()
            .Where(c => courseIds.Contains(c.Id) && c.IsActive)
            .OrderBy(c => c.Title)
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<RematchHistoryItemDto>> HistoryAsync(Guid studentId, Guid? courseId, CancellationToken ct)
    {
        var query = sets.Query().Where(s => s.StudentId == studentId && s.Status == RematchStatus.Completed);
        if (courseId is { } id) query = query.Where(s => s.CourseId == id);
        var rows = await query
            .OrderByDescending(s => s.CompletedAtUtc)
            .Take(HistorySize)
            .Select(s => new
            {
                s.Id, s.CourseId, CourseTitle = s.Course!.Title, s.CompletedAtUtc, s.CorrectCount, s.QuestionCount, s.XpAwarded,
                TopicIds = s.Questions.Select(q => q.TopicId).Distinct().ToList()
            })
            .ToListAsync(ct);
        var names = await TopicNamesAsync(rows.SelectMany(r => r.TopicIds), ct);
        return rows.Select(r => new RematchHistoryItemDto(
                r.Id, r.CourseId, r.CourseTitle, r.CompletedAtUtc!.Value, r.CorrectCount, r.QuestionCount, r.XpAwarded,
                r.TopicIds.Where(names.ContainsKey).Select(t => names[t]).OrderBy(n => n).ToList()))
            .ToList();
    }

    private async Task<RematchSet> LoadAsync(Guid setId, CancellationToken ct) =>
        await sets.Query()
            .Include(s => s.Course)
            .Include(s => s.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(s => s.Id == setId, ct)
        ?? throw new NotFoundException(nameof(RematchSet), setId);

    private async Task<RematchSetDto> ToDtoAsync(RematchSet set, CancellationToken ct)
    {
        var names = await TopicNamesAsync(set.Questions.Select(q => q.TopicId), ct);
        return new RematchSetDto(
            set.Id, set.CourseId, set.Course?.Title ?? "", set.Status,
            set.QuestionCount, set.AnsweredCount, set.CorrectCount, set.XpAwarded,
            set.CreatedAtUtc, set.CompletedAtUtc,
            set.Questions.OrderBy(q => q.SortOrder).Select(q =>
            {
                var answered = q.AnsweredAtUtc is not null;
                return new RematchQuestionDto(
                    q.Id, q.SortOrder, q.QuestionType, q.QuestionText, names.GetValueOrDefault(q.TopicId, ""),
                    q.Options.OrderBy(o => o.SortOrder).Select(o => new RematchOptionDto(o.Id, o.OptionText)).ToList(),
                    answered, answered ? q.IsCorrect : null, q.SelectedOptionId, q.AnswerText,
                    answered ? q.Options.FirstOrDefault(o => o.IsCorrect)?.Id : null,
                    answered ? q.CorrectAnswer : null,
                    answered ? q.Explanation : null);
            }).ToList());
    }

    private async Task<Dictionary<Guid, string>> TopicNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new();
        return await topics.Query().Where(t => list.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
    }

    private async Task<Student> RequireMyStudentAsync(CancellationToken ct) =>
        await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
        ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));
}
