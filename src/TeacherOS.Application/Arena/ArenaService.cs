using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Arena;

public interface IArenaService
{
    // Builder (staff)
    Task<IReadOnlyList<ArenaListItemDto>> ListAsync(CancellationToken ct = default);
    Task<ArenaDto> GetAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaDto> CreateAsync(CreateArenaRequest request, CancellationToken ct = default);
    Task<ArenaDto> UpdateAsync(Guid arenaId, UpdateArenaRequest request, CancellationToken ct = default);
    Task<ArenaDto> ReplaceQuestionsAsync(Guid arenaId, ReplaceArenaQuestionsRequest request, CancellationToken ct = default);
    Task<ArenaDto> ImportFromExamAsync(Guid arenaId, Guid examId, CancellationToken ct = default);
    Task<ArenaDto> ImportFromBankAsync(Guid arenaId, ImportFromBankRequest request, CancellationToken ct = default);
    Task<ArenaDto> GenerateQuestionsAsync(Guid arenaId, GenerateArenaQuestionsRequest request, CancellationToken ct = default);
    /// <summary>Retags questions with topics — open in every state, finished games included:
    /// the topic never reaches the players, it only decides where their answers count.</summary>
    Task<ArenaDto> SetQuestionTopicsAsync(Guid arenaId, SetQuestionTopicsRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaResultsDto> GetResultsAsync(Guid arenaId, CancellationToken ct = default);

    // Host controls (staff)
    Task<ArenaStateDto> OpenLobbyAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaStateDto> NextQuestionAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaStateDto> RevealAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaStateDto> FinishAsync(Guid arenaId, CancellationToken ct = default);

    // Players (students)
    Task<IReadOnlyList<OpenArenaDto>> GetMyOpenArenasAsync(CancellationToken ct = default);
    Task<ArenaStateDto> JoinAsync(JoinArenaRequest request, CancellationToken ct = default);
    Task<ArenaStateDto> JoinByIdAsync(Guid arenaId, CancellationToken ct = default);
    Task<ArenaAnswerAckDto> AnswerAsync(Guid arenaId, SubmitArenaAnswerRequest request, CancellationToken ct = default);

    // Everyone in the room
    Task<ArenaStateDto> GetStateAsync(Guid arenaId, CancellationToken ct = default);
}

/// <summary>
/// The live-game engine. The host's REST calls move the state machine
/// (Draft → Lobby → Question ⇄ Reveal → Finished); the service is the single writer, so the
/// clock is authoritative here (answers after the deadline plus a small grace are refused
/// no matter what a client says) and every transition is pushed to the room through
/// <see cref="IArenaRealtimeNotifier"/>. Finishing converts scores into XP ledger rows and
/// tells parents how their child did — a good round in class becomes a message at home.
/// </summary>
public sealed class ArenaService(
    IRepository<Domain.Arena.Arena> arenas,
    IRepository<ArenaQuestion> questions,
    IRepository<ArenaPlayer> players,
    IRepository<ArenaAnswer> answers,
    IRepository<StudentXpEvent> xpEvents,
    IRepository<Course> courses,
    IRepository<Group> groups,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IRepository<Exam> exams,
    IRepository<Question> bankQuestions,
    ITopicService topicService,
    IAiToolsService aiTools,
    INotificationService notificationService,
    IArenaRealtimeNotifier realtime,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<CreateArenaRequest> createValidator,
    IValidator<UpdateArenaRequest> updateValidator,
    IValidator<ReplaceArenaQuestionsRequest> questionsValidator,
    IValidator<GenerateArenaQuestionsRequest> generateValidator) : IArenaService
{
    private const int MaxQuestions = 50;

    private bool IsStaff =>
        currentUser.IsInRole(RoleNames.Teacher) ||
        currentUser.IsInRole(RoleNames.CenterAdmin) ||
        currentUser.IsInRole(RoleNames.PlatformAdmin);

    // -----------------------------------------------------------------------
    // Builder
    // -----------------------------------------------------------------------

    public async Task<IReadOnlyList<ArenaListItemDto>> ListAsync(CancellationToken ct = default)
    {
        RequireStaff();
        return await arenas.Query()
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => new ArenaListItemDto(
                a.Id, a.Title, a.Course!.Title, a.Group != null ? a.Group.Name : null, a.JoinCode, a.Status,
                a.Questions.Count, a.Players.Count, a.CreatedAtUtc, a.FinishedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<ArenaDto> GetAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadBuilderAsync(arenaId, ct);
        return ToBuilderDto(arena);
    }

    public async Task<ArenaDto> CreateAsync(CreateArenaRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        await createValidator.ValidateAndThrowAsync(request, ct);
        var tenantId = currentUser.TenantId ?? throw new ForbiddenAccessException();

        var course = await courses.GetByIdAsync(request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);
        if (request.GroupId is { } groupId)
        {
            var group = await groups.GetByIdAsync(groupId, ct) ?? throw new NotFoundException(nameof(Group), groupId);
            if (group.CourseId != course.Id)
                throw new ConflictException(ValidationMessages.L(
                    "The group does not belong to the selected course.", "المجموعة لا تنتمي إلى الكورس المحدد."));
        }

        var arena = new Domain.Arena.Arena
        {
            TenantId = tenantId,
            CourseId = course.Id,
            GroupId = request.GroupId,
            Title = request.Title.Trim(),
            JoinCode = await NewJoinCodeAsync(ct),
            DefaultTimeLimitSeconds = request.DefaultTimeLimitSeconds,
            HostUserId = currentUser.UserId ?? Guid.Empty
        };
        await arenas.AddAsync(arena, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> UpdateAsync(Guid arenaId, UpdateArenaRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        await updateValidator.ValidateAndThrowAsync(request, ct);
        var arena = await LoadBuilderAsync(arenaId, ct);
        RequireEditable(arena);

        if (request.GroupId is { } groupId)
        {
            var group = await groups.GetByIdAsync(groupId, ct) ?? throw new NotFoundException(nameof(Group), groupId);
            if (group.CourseId != arena.CourseId)
                throw new ConflictException(ValidationMessages.L(
                    "The group does not belong to the arena's course.", "المجموعة لا تنتمي إلى كورس الساحة."));
        }
        arena.GroupId = request.GroupId;
        arena.Title = request.Title.Trim();
        arena.DefaultTimeLimitSeconds = request.DefaultTimeLimitSeconds;
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> ReplaceQuestionsAsync(Guid arenaId, ReplaceArenaQuestionsRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        await questionsValidator.ValidateAndThrowAsync(request, ct);
        var arena = await LoadBuilderAsync(arenaId, ct);
        RequireEditable(arena);

        foreach (var q in arena.Questions.ToList()) questions.Remove(q);
        arena.Questions.Clear();
        await AppendQuestionsAsync(arena, request.Questions, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> ImportFromExamAsync(Guid arenaId, Guid examId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadBuilderAsync(arenaId, ct);
        RequireEditable(arena);

        var exam = await exams.Query()
            .Include(e => e.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(e => e.Id == examId, ct)
            ?? throw new NotFoundException(nameof(Exam), examId);

        var payloads = exam.Questions
            .OrderBy(q => q.SortOrder)
            .Select(q => q.QuestionType switch
            {
                QuestionType.Mcq => new ArenaQuestionPayload(
                    ArenaQuestionType.Mcq, q.QuestionText,
                    q.Options.OrderBy(o => o.SortOrder).Select(o => new ArenaOptionPayload(o.OptionText, o.IsCorrect)).ToList(),
                    Explanation: q.Explanation, TopicId: q.TopicId),
                QuestionType.TrueFalse => new ArenaQuestionPayload(
                    ArenaQuestionType.TrueFalse, q.QuestionText, TrueFalseOptions(q.CorrectAnswer),
                    Explanation: q.Explanation, TopicId: q.TopicId),
                _ => null
            })
            .Where(p => p is not null && p.Options.Any(o => o.IsCorrect))
            .Cast<ArenaQuestionPayload>()
            .ToList();

        if (payloads.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "That exam has no multiple-choice or true/false questions to import.",
                "هذا الامتحان لا يحتوي على أسئلة اختيار من متعدد أو صح/خطأ لاستيرادها."));

        await AppendQuestionsAsync(arena, payloads, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> ImportFromBankAsync(Guid arenaId, ImportFromBankRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadBuilderAsync(arenaId, ct);
        RequireEditable(arena);
        if (request.QuestionIds is not { Count: > 0 })
            throw new ConflictException(ValidationMessages.L("Pick at least one question.", "اختر سؤالًا واحدًا على الأقل."));

        var ids = request.QuestionIds.Distinct().ToList();
        var bank = await bankQuestions.Query()
            .Include(q => q.Choices)
            .Where(q => ids.Contains(q.Id))
            .ToListAsync(ct);
        // Keep the teacher's pick order.
        var ordered = ids.Select(id => bank.FirstOrDefault(q => q.Id == id)).Where(q => q is not null).Cast<Question>();

        var payloads = ordered
            .Select(q => q.QuestionType switch
            {
                BankQuestionType.Mcq => new ArenaQuestionPayload(
                    ArenaQuestionType.Mcq, q.QuestionText,
                    q.Choices.OrderBy(c => c.DisplayOrder).Select(c => new ArenaOptionPayload(c.ChoiceText, c.IsCorrect)).ToList(),
                    Explanation: q.Explanation, TopicId: q.TopicId),
                BankQuestionType.TrueFalse => new ArenaQuestionPayload(
                    ArenaQuestionType.TrueFalse, q.QuestionText, TrueFalseOptions(q.CorrectAnswer),
                    Explanation: q.Explanation, TopicId: q.TopicId),
                _ => null
            })
            .Where(p => p is not null && p.Options.Any(o => o.IsCorrect))
            .Cast<ArenaQuestionPayload>()
            .ToList();

        if (payloads.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "None of the selected bank questions are multiple-choice or true/false.",
                "لا يوجد بين الأسئلة المختارة أسئلة اختيار من متعدد أو صح/خطأ."));

        await AppendQuestionsAsync(arena, payloads, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> GenerateQuestionsAsync(Guid arenaId, GenerateArenaQuestionsRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        await generateValidator.ValidateAndThrowAsync(request, ct);
        var arena = await LoadBuilderAsync(arenaId, ct);
        RequireEditable(arena);

        var course = await courses.Query()
            .Where(c => c.Id == arena.CourseId)
            .Select(c => new { c.Title, c.GradeLevel, SubjectName = c.Subject!.Name })
            .FirstAsync(ct);

        // Reuse the exam generator (and its offline stub) restricted to tap-to-answer formats.
        var generated = await aiTools.GenerateExamAsync(new GenerateExamRequest(
            course.SubjectName, course.GradeLevel ?? "General", request.Topic, request.Difficulty,
            request.QuestionCount, ["Mcq", "TrueFalse"], request.Language), ct);

        // Every generated question is about the topic the teacher asked for, so it is tagged with it.
        var topic = request.Topic.Trim();
        var payloads = generated.Questions
            .Select(q => q.QuestionType switch
            {
                QuestionType.Mcq => new ArenaQuestionPayload(
                    ArenaQuestionType.Mcq, q.QuestionText,
                    q.Options.Select(o => new ArenaOptionPayload(o.OptionText, o.IsCorrect)).ToList(),
                    Explanation: q.Explanation, TopicName: topic),
                QuestionType.TrueFalse => new ArenaQuestionPayload(
                    ArenaQuestionType.TrueFalse, q.QuestionText, TrueFalseOptions(q.CorrectAnswer),
                    Explanation: q.Explanation, TopicName: topic),
                _ => null
            })
            .Where(p => p is not null && p.Options.Count >= 2 && p.Options.Any(o => o.IsCorrect))
            .Cast<ArenaQuestionPayload>()
            .ToList();

        if (payloads.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "The AI returned no usable questions. Try again.", "لم يُرجع الذكاء الاصطناعي أسئلة صالحة. حاول مرة أخرى."));

        await AppendQuestionsAsync(arena, payloads, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task<ArenaDto> SetQuestionTopicsAsync(Guid arenaId, SetQuestionTopicsRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadBuilderAsync(arenaId, ct);

        var items = request.Items ?? [];
        var byId = arena.Questions.ToDictionary(q => q.Id);
        var unknown = items.FirstOrDefault(i => !byId.ContainsKey(i.QuestionId));
        if (unknown is not null)
            throw new NotFoundException(nameof(ArenaQuestion), unknown.QuestionId);

        var topicIds = await topicService.ResolveAsync(
            arena.CourseId, items.Select(i => (TopicRef?)new TopicRef(i.TopicId, i.TopicName)).ToList(), ct);
        for (var i = 0; i < items.Count; i++)
            byId[items[i].QuestionId].TopicId = topicIds[i];

        await unitOfWork.SaveChangesAsync(ct);
        return ToBuilderDto(await LoadBuilderAsync(arena.Id, ct));
    }

    public async Task DeleteAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await arenas.GetByIdAsync(arenaId, ct) ?? throw new NotFoundException("Arena", arenaId);
        if (arena.Status is ArenaStatus.Question or ArenaStatus.Reveal)
            throw new ConflictException(ValidationMessages.L(
                "Finish the running game before deleting it.", "أنهِ اللعبة الجارية قبل حذفها."));
        arenas.Remove(arena);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<ArenaResultsDto> GetResultsAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadLiveAsync(arenaId, ct);
        var allAnswers = await answers.Query()
            .Where(a => a.Player!.ArenaId == arenaId)
            .ToListAsync(ct);
        var playerCount = arena.Players.Count;

        var questionResults = arena.Questions.OrderBy(q => q.SortOrder).Select(q =>
        {
            var qa = allAnswers.Where(a => a.ArenaQuestionId == q.Id).ToList();
            var correct = qa.Count(a => a.IsCorrect);
            return new ArenaQuestionResultDto(
                q.Id, q.SortOrder, q.QuestionText, qa.Count, correct,
                playerCount == 0 ? 0 : Math.Round(100m * correct / playerCount, 1),
                qa.Where(a => a.IsCorrect).Select(a => (int?)a.ResponseMs).Min(),
                Distribution(q, qa));
        }).ToList();

        var totalPossible = playerCount * arena.Questions.Count;
        decimal? classAccuracy = totalPossible == 0
            ? null
            : Math.Round(100m * allAnswers.Count(a => a.IsCorrect) / totalPossible, 1);

        return new ArenaResultsDto(
            arena.Id, arena.Title, arena.Course!.Title, arena.Group?.Name, arena.Status,
            arena.StartedAtUtc, arena.FinishedAtUtc, playerCount, classAccuracy,
            questionResults, Leaderboard(arena, allAnswers, CurrentQuestion(arena)?.Id));
    }

    // -----------------------------------------------------------------------
    // Host controls
    // -----------------------------------------------------------------------

    public async Task<ArenaStateDto> OpenLobbyAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadLiveAsync(arenaId, ct);
        if (arena.Status == ArenaStatus.Finished) throw Finished();
        if (arena.Status != ArenaStatus.Draft) return await BuildStateAsync(arena, ct);
        if (arena.Questions.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "Add at least one question before opening the lobby.", "أضف سؤالًا واحدًا على الأقل قبل فتح الصالة."));

        arena.Status = ArenaStatus.Lobby;
        arena.HostUserId = currentUser.UserId ?? arena.HostUserId;
        await unitOfWork.SaveChangesAsync(ct);
        await realtime.LobbyUpdatedAsync(Audience(arena), ToLobby(arena), ct);
        return await BuildStateAsync(arena, ct);
    }

    public async Task<ArenaStateDto> NextQuestionAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadLiveAsync(arenaId, ct);
        if (arena.Status == ArenaStatus.Finished) throw Finished();
        if (arena.Status == ArenaStatus.Draft)
            throw new ConflictException(ValidationMessages.L("Open the lobby first.", "افتح الصالة أولًا."));
        if (arena.Status == ArenaStatus.Question)
            throw new ConflictException(ValidationMessages.L(
                "Reveal the current question before moving on.", "اكشف إجابة السؤال الحالي قبل الانتقال."));

        var next = arena.CurrentQuestionIndex + 1;
        if (next >= arena.Questions.Count)
            return await FinishAsync(arenaId, ct);

        var question = arena.Questions.OrderBy(q => q.SortOrder).ElementAt(next);
        var now = clock.UtcNow;
        arena.CurrentQuestionIndex = next;
        arena.Status = ArenaStatus.Question;
        arena.StartedAtUtc ??= now;
        arena.QuestionStartedAtUtc = now;
        arena.QuestionEndsAtUtc = now.AddSeconds(TimeLimit(arena, question));
        await unitOfWork.SaveChangesAsync(ct);

        await realtime.QuestionStartedAsync(Audience(arena), ToLiveQuestion(arena, question), ct);
        return await BuildStateAsync(arena, ct);
    }

    public async Task<ArenaStateDto> RevealAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadLiveAsync(arenaId, ct);
        if (arena.Status == ArenaStatus.Finished) throw Finished();
        if (arena.Status == ArenaStatus.Reveal) return await BuildStateAsync(arena, ct);
        if (arena.Status != ArenaStatus.Question)
            throw new ConflictException(ValidationMessages.L("No question is on screen.", "لا يوجد سؤال معروض."));

        arena.Status = ArenaStatus.Reveal;
        await unitOfWork.SaveChangesAsync(ct);

        var reveal = await BuildRevealAsync(arena, ct);
        await realtime.RevealedAsync(Audience(arena), reveal, ct);
        return await BuildStateAsync(arena, ct);
    }

    public async Task<ArenaStateDto> FinishAsync(Guid arenaId, CancellationToken ct = default)
    {
        RequireStaff();
        var arena = await LoadLiveAsync(arenaId, ct);
        if (arena.Status == ArenaStatus.Finished) return await BuildStateAsync(arena, ct);
        if (arena.Status == ArenaStatus.Draft)
            throw new ConflictException(ValidationMessages.L("The game has not started.", "لم تبدأ اللعبة بعد."));

        var allAnswers = await answers.Query().Where(a => a.Player!.ArenaId == arenaId).ToListAsync(ct);
        var ranked = RankPlayers(arena.Players);
        var questionCount = arena.Questions.Count;
        var now = clock.UtcNow;

        // Fastest correct answer per question — the "lightning" award.
        var fastestByQuestion = allAnswers
            .Where(a => a.IsCorrect)
            .GroupBy(a => a.ArenaQuestionId)
            .Select(g => g.OrderBy(a => a.ResponseMs).ThenBy(a => a.AnsweredAtUtc).First().ArenaPlayerId)
            .GroupBy(pid => pid)
            .ToDictionary(g => g.Key, g => g.Count());

        var awards = new List<ArenaXpAwardDto>();
        var rank = 0;
        foreach (var player in ranked)
        {
            rank++;
            player.FinalRank = rank;
            var earned = XpRules.AwardsFor(
                rank, player.AnsweredCount, player.CorrectCount, questionCount, player.BestStreak,
                fastestByQuestion.GetValueOrDefault(player.Id), arena.Title);
            foreach (var (source, points, label) in earned)
            {
                await xpEvents.AddAsync(new StudentXpEvent
                {
                    TenantId = arena.TenantId,
                    StudentId = player.StudentId,
                    Source = source,
                    Points = points,
                    ReferenceId = arena.Id,
                    Label = label,
                    CreatedAtUtc = now
                }, ct);
                awards.Add(new ArenaXpAwardDto(player.StudentId, source, points, label));
            }
            player.XpAwarded = earned.Sum(e => e.Points);
        }

        arena.Status = ArenaStatus.Finished;
        arena.FinishedAtUtc = now;
        arena.QuestionStartedAtUtc = null;
        arena.QuestionEndsAtUtc = null;
        await unitOfWork.SaveChangesAsync(ct);

        // Parents hear about every finish — positive news travels home too, not only absences.
        foreach (var player in ranked.Where(p => p.AnsweredCount > 0))
            await notificationService.NotifyArenaResultAsync(
                player.StudentId, arena.Title, player.FinalRank ?? 0, ranked.Count, player.XpAwarded, ct);

        var final = new ArenaFinalDto(arena.Id, arena.Title, questionCount, Leaderboard(arena, allAnswers, null), awards);
        await realtime.FinishedAsync(Audience(arena), final, ct);
        return await BuildStateAsync(arena, ct);
    }

    // -----------------------------------------------------------------------
    // Players
    // -----------------------------------------------------------------------

    public async Task<IReadOnlyList<OpenArenaDto>> GetMyOpenArenasAsync(CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var (groupIds, courseIds) = await MyScopeAsync(student.Id, ct);

        return await arenas.Query()
            .Where(a => a.Status == ArenaStatus.Lobby || a.Status == ArenaStatus.Question || a.Status == ArenaStatus.Reveal)
            .Where(a => (a.GroupId != null && groupIds.Contains(a.GroupId.Value)) ||
                        (a.GroupId == null && courseIds.Contains(a.CourseId)))
            .OrderByDescending(a => a.UpdatedAtUtc ?? a.CreatedAtUtc)
            .Select(a => new OpenArenaDto(
                a.Id, a.Title, a.Course!.Title, a.Group != null ? a.Group.Name : null, a.Status,
                a.Players.Count, a.Players.Any(p => p.StudentId == student.Id)))
            .ToListAsync(ct);
    }

    public async Task<ArenaStateDto> JoinAsync(JoinArenaRequest request, CancellationToken ct = default)
    {
        var code = new string((request.Code ?? "").Where(char.IsDigit).ToArray());
        if (code.Length != 6)
            throw new ConflictException(ValidationMessages.L("Enter the 6-digit game code.", "أدخل كود اللعبة المكوّن من 6 أرقام."));

        var arena = await arenas.Query()
            .Where(a => a.JoinCode == code && a.Status != ArenaStatus.Finished && a.Status != ArenaStatus.Draft)
            .Select(a => a.Id)
            .FirstOrDefaultAsync(ct);
        if (arena == Guid.Empty)
            throw new NotFoundException("Arena", code);
        return await JoinByIdAsync(arena, ct);
    }

    public async Task<ArenaStateDto> JoinByIdAsync(Guid arenaId, CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var arena = await LoadLiveAsync(arenaId, ct);
        if (arena.Status is ArenaStatus.Draft or ArenaStatus.Finished)
            throw new ConflictException(ValidationMessages.L("This game is not open.", "هذه اللعبة غير مفتوحة."));

        var existing = arena.Players.FirstOrDefault(p => p.StudentId == student.Id);
        if (existing is null)
        {
            await EnsureEligibleAsync(arena, student.Id, ct);
            var player = new ArenaPlayer
            {
                TenantId = arena.TenantId,
                ArenaId = arena.Id,
                StudentId = student.Id,
                Name = student.FullName,
                NameAr = string.IsNullOrWhiteSpace(student.FullNameAr) ? null : student.FullNameAr,
                JoinedAtUtc = clock.UtcNow
            };
            // Collection first, then the explicit add: EF's fix-up on AddAsync sees the seat is
            // already in the navigation and does not append it a second time.
            arena.Players.Add(player);
            await players.AddAsync(player, ct);
            await unitOfWork.SaveChangesAsync(ct);
            await realtime.LobbyUpdatedAsync(Audience(arena), ToLobby(arena), ct);
        }
        return await BuildStateAsync(arena, ct);
    }

    public async Task<ArenaAnswerAckDto> AnswerAsync(Guid arenaId, SubmitArenaAnswerRequest request, CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        var arena = await LoadLiveAsync(arenaId, ct);
        var player = arena.Players.FirstOrDefault(p => p.StudentId == student.Id)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("Join the game first.", "انضم إلى اللعبة أولًا."));

        var question = CurrentQuestion(arena);
        if (arena.Status != ArenaStatus.Question || question is null || question.Id != request.QuestionId)
            return new ArenaAnswerAckDto(false, 0, arena.Players.Count, "closed");

        var now = clock.UtcNow;
        var startedAt = arena.QuestionStartedAtUtc ?? now;
        var endsAt = arena.QuestionEndsAtUtc ?? now;
        if (now > endsAt + XpRules.AnswerGrace)
            return new ArenaAnswerAckDto(false, await AnsweredCountAsync(question.Id, ct), arena.Players.Count, "late");

        var already = await answers.Query()
            .AnyAsync(a => a.ArenaPlayerId == player.Id && a.ArenaQuestionId == question.Id, ct);
        if (already)
            return new ArenaAnswerAckDto(false, await AnsweredCountAsync(question.Id, ct), arena.Players.Count, "duplicate");

        var option = question.Options.FirstOrDefault(o => o.Id == request.OptionId)
            ?? throw new NotFoundException("Option", request.OptionId);

        var responseMs = (int)Math.Clamp((now - startedAt).TotalMilliseconds, 0, int.MaxValue);
        var points = XpRules.QuestionPoints(option.IsCorrect, question.Points, responseMs, TimeLimit(arena, question), player.CurrentStreak);

        await answers.AddAsync(new ArenaAnswer
        {
            ArenaPlayerId = player.Id,
            ArenaQuestionId = question.Id,
            SelectedOptionId = option.Id,
            AnsweredAtUtc = now,
            ResponseMs = responseMs,
            IsCorrect = option.IsCorrect,
            PointsAwarded = points
        }, ct);

        player.AnsweredCount++;
        if (option.IsCorrect)
        {
            player.CorrectCount++;
            player.CurrentStreak++;
            player.BestStreak = Math.Max(player.BestStreak, player.CurrentStreak);
            player.Score += points;
        }
        else
        {
            player.CurrentStreak = 0;
        }
        await unitOfWork.SaveChangesAsync(ct);

        var answered = await AnsweredCountAsync(question.Id, ct);
        await realtime.AnswerCountChangedAsync(Audience(arena), new ArenaAnswerCountDto(arena.Id, question.Id, answered, arena.Players.Count), ct);
        return new ArenaAnswerAckDto(true, answered, arena.Players.Count, null);
    }

    public async Task<ArenaStateDto> GetStateAsync(Guid arenaId, CancellationToken ct = default)
    {
        var arena = await LoadLiveAsync(arenaId, ct);
        if (!IsStaff)
        {
            var student = await RequireMyStudentAsync(ct);
            if (arena.Players.All(p => p.StudentId != student.Id))
                await EnsureEligibleAsync(arena, student.Id, ct); // may look before joining
        }
        return await BuildStateAsync(arena, ct);
    }

    // -----------------------------------------------------------------------
    // Internals
    // -----------------------------------------------------------------------

    private void RequireStaff()
    {
        if (!IsStaff) throw new ForbiddenAccessException();
    }

    private static void RequireEditable(Domain.Arena.Arena arena)
    {
        if (arena.Status is not (ArenaStatus.Draft or ArenaStatus.Lobby))
            throw new ConflictException(ValidationMessages.L(
                "Questions are locked once the game has started.", "تُقفل الأسئلة بمجرد بدء اللعبة."));
    }

    private static ConflictException Finished() => new(ValidationMessages.L(
        "This game has already finished.", "انتهت هذه اللعبة بالفعل."));

    private async Task<Domain.Arena.Arena> LoadBuilderAsync(Guid arenaId, CancellationToken ct) =>
        await arenas.Query()
            .Include(a => a.Course)
            .Include(a => a.Group)
            .Include(a => a.Questions).ThenInclude(q => q.Options)
            .Include(a => a.Questions).ThenInclude(q => q.Topic)
            .Include(a => a.Players).ThenInclude(p => p.Student)
            .FirstOrDefaultAsync(a => a.Id == arenaId, ct)
        ?? throw new NotFoundException("Arena", arenaId);

    private Task<Domain.Arena.Arena> LoadLiveAsync(Guid arenaId, CancellationToken ct) => LoadBuilderAsync(arenaId, ct);

    private async Task<string> NewJoinCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var code = Random.Shared.Next(100000, 999999).ToString();
            var taken = await arenas.Query().AnyAsync(a => a.JoinCode == code && a.Status != ArenaStatus.Finished, ct);
            if (!taken) return code;
        }
        throw new ConflictException(ValidationMessages.L(
            "Could not allocate a game code. Try again.", "تعذّر توليد كود للعبة. حاول مرة أخرى."));
    }

    private static IReadOnlyList<ArenaOptionPayload> TrueFalseOptions(string? correctAnswer)
    {
        var isTrue = string.Equals(correctAnswer?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        var isFalse = string.Equals(correctAnswer?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        if (!isTrue && !isFalse) return [];
        return [new ArenaOptionPayload("True", isTrue), new ArenaOptionPayload("False", isFalse)];
    }

    private static ArenaQuestion BuildQuestion(Guid arenaId, ArenaQuestionPayload payload, int sortOrder)
    {
        var question = new ArenaQuestion
        {
            ArenaId = arenaId,
            SortOrder = sortOrder,
            QuestionType = payload.QuestionType,
            QuestionText = payload.QuestionText.Trim(),
            TimeLimitSeconds = payload.TimeLimitSeconds,
            Points = payload.Points <= 0 ? 1000 : payload.Points,
            Explanation = string.IsNullOrWhiteSpace(payload.Explanation) ? null : payload.Explanation.Trim()
        };
        var options = payload.QuestionType == ArenaQuestionType.TrueFalse && payload.Options.Count != 2
            ? TrueFalseOptions(payload.Options.FirstOrDefault(o => o.IsCorrect)?.OptionText)
            : payload.Options;
        var order = 0;
        foreach (var o in options)
            question.Options.Add(new ArenaOption
            {
                ArenaQuestionId = question.Id,
                OptionText = o.OptionText.Trim(),
                IsCorrect = o.IsCorrect,
                SortOrder = order++
            });
        return question;
    }

    /// <summary>
    /// The new rows carry client-generated ids, so navigation discovery on the tracked arena
    /// would mark them Modified (an UPDATE hitting 0 rows). Explicit adds mark each question
    /// and its options as inserts.
    /// </summary>
    private async Task AppendQuestionsAsync(Domain.Arena.Arena arena, IReadOnlyList<ArenaQuestionPayload> payloads, CancellationToken ct)
    {
        var order = arena.Questions.Count == 0 ? 0 : arena.Questions.Max(q => q.SortOrder) + 1;
        if (arena.Questions.Count + payloads.Count > MaxQuestions)
            throw new ConflictException(ValidationMessages.L(
                $"An arena holds at most {MaxQuestions} questions.", $"تتسع الساحة لـ {MaxQuestions} سؤالًا كحد أقصى."));
        var topicIds = await topicService.ResolveAsync(
            arena.CourseId, payloads.Select(p => (TopicRef?)new TopicRef(p.TopicId, p.TopicName)).ToList(), ct);
        for (var i = 0; i < payloads.Count; i++)
        {
            var question = BuildQuestion(arena.Id, payloads[i], order++);
            question.TopicId = topicIds[i];
            arena.Questions.Add(question);
            await questions.AddAsync(question, ct);
        }
    }

    private static int TimeLimit(Domain.Arena.Arena arena, ArenaQuestion question) =>
        Math.Max(5, question.TimeLimitSeconds ?? arena.DefaultTimeLimitSeconds);

    private static ArenaQuestion? CurrentQuestion(Domain.Arena.Arena arena) =>
        arena.CurrentQuestionIndex < 0 || arena.CurrentQuestionIndex >= arena.Questions.Count
            ? null
            : arena.Questions.OrderBy(q => q.SortOrder).ElementAt(arena.CurrentQuestionIndex);

    private Task<int> AnsweredCountAsync(Guid questionId, CancellationToken ct) =>
        answers.Query().CountAsync(a => a.ArenaQuestionId == questionId, ct);

    private ArenaAudience Audience(Domain.Arena.Arena arena)
    {
        var userIds = new List<Guid> { arena.HostUserId };
        if (currentUser.UserId is { } me) userIds.Add(me);
        userIds.AddRange(arena.Players.Where(p => p.Student?.UserId != null).Select(p => p.Student!.UserId!.Value));
        return new ArenaAudience(arena.TenantId, userIds.Distinct().ToList());
    }

    private async Task<Student> RequireMyStudentAsync(CancellationToken ct) =>
        await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
        ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

    private async Task<(HashSet<Guid> GroupIds, HashSet<Guid> CourseIds)> MyScopeAsync(Guid studentId, CancellationToken ct)
    {
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        return (scope.Select(s => s.GroupId).ToHashSet(), scope.Select(s => s.CourseId).ToHashSet());
    }

    private async Task EnsureEligibleAsync(Domain.Arena.Arena arena, Guid studentId, CancellationToken ct)
    {
        var (groupIds, courseIds) = await MyScopeAsync(studentId, ct);
        var eligible = arena.GroupId is { } g ? groupIds.Contains(g) : courseIds.Contains(arena.CourseId);
        if (!eligible)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This game is for another group.", "هذه اللعبة لمجموعة أخرى."));
    }

    private static List<ArenaPlayer> RankPlayers(IEnumerable<ArenaPlayer> source) =>
        source.OrderByDescending(p => p.Score)
              .ThenByDescending(p => p.CorrectCount)
              .ThenBy(p => p.JoinedAtUtc)
              .ToList();

    private static IReadOnlyList<ArenaPlayerDto> Leaderboard(Domain.Arena.Arena arena, IReadOnlyList<ArenaAnswer> allAnswers, Guid? lastQuestionId)
    {
        var last = lastQuestionId is null
            ? new Dictionary<Guid, ArenaAnswer>()
            : allAnswers.Where(a => a.ArenaQuestionId == lastQuestionId).ToDictionary(a => a.ArenaPlayerId);
        return RankPlayers(arena.Players).Select((p, i) =>
        {
            last.TryGetValue(p.Id, out var la);
            return new ArenaPlayerDto(
                p.Id, p.StudentId, p.Name, p.NameAr, p.Score, i + 1, p.CorrectCount, p.AnsweredCount, p.CurrentStreak,
                la?.PointsAwarded, la?.IsCorrect, p.XpAwarded == 0 && p.FinalRank is null ? null : p.XpAwarded);
        }).ToList();
    }

    private static ArenaLobbyDto ToLobby(Domain.Arena.Arena arena) =>
        new(arena.Id, arena.JoinCode, arena.Status, arena.Players.Count, Leaderboard(arena, [], null));

    private static ArenaLiveQuestionDto ToLiveQuestion(Domain.Arena.Arena arena, ArenaQuestion question) =>
        new(arena.Id, question.Id, arena.CurrentQuestionIndex, arena.Questions.Count, question.QuestionType,
            question.QuestionText,
            question.Options.OrderBy(o => o.SortOrder).Select(o => new ArenaLiveOptionDto(o.Id, o.OptionText, o.SortOrder)).ToList(),
            TimeLimit(arena, question), question.Points,
            arena.QuestionStartedAtUtc ?? DateTime.MinValue, arena.QuestionEndsAtUtc ?? DateTime.MinValue);

    private static IReadOnlyList<ArenaOptionStatDto> Distribution(ArenaQuestion question, IReadOnlyList<ArenaAnswer> questionAnswers) =>
        question.Options.OrderBy(o => o.SortOrder)
            .Select(o => new ArenaOptionStatDto(o.Id, o.OptionText, o.IsCorrect, questionAnswers.Count(a => a.SelectedOptionId == o.Id)))
            .ToList();

    private async Task<ArenaRevealDto> BuildRevealAsync(Domain.Arena.Arena arena, CancellationToken ct)
    {
        var question = CurrentQuestion(arena)!;
        var allAnswers = await answers.Query().Where(a => a.Player!.ArenaId == arena.Id).ToListAsync(ct);
        var qa = allAnswers.Where(a => a.ArenaQuestionId == question.Id).ToList();
        return new ArenaRevealDto(
            arena.Id, question.Id, arena.CurrentQuestionIndex, arena.Questions.Count, question.QuestionText,
            question.Options.Where(o => o.IsCorrect).Select(o => o.Id).ToList(),
            question.Explanation,
            Distribution(question, qa),
            Leaderboard(arena, allAnswers, question.Id),
            arena.CurrentQuestionIndex >= arena.Questions.Count - 1);
    }

    private async Task<ArenaStateDto> BuildStateAsync(Domain.Arena.Arena arena, CancellationToken ct)
    {
        var isHost = IsStaff;
        ArenaPlayer? me = null;
        if (!isHost && currentUser.UserId is { } uid)
            me = arena.Players.FirstOrDefault(p => p.Student?.UserId == uid)
                 ?? await players.Query().FirstOrDefaultAsync(p => p.ArenaId == arena.Id && p.Student!.UserId == uid, ct);

        var question = CurrentQuestion(arena);
        var allAnswers = await answers.Query().Where(a => a.Player!.ArenaId == arena.Id).ToListAsync(ct);
        var myAnswered = me is not null && question is not null &&
                         allAnswers.Any(a => a.ArenaPlayerId == me.Id && a.ArenaQuestionId == question.Id);

        ArenaLiveQuestionDto? live = arena.Status is ArenaStatus.Question or ArenaStatus.Reveal && question is not null
            ? ToLiveQuestion(arena, question) : null;
        ArenaRevealDto? reveal = arena.Status == ArenaStatus.Reveal ? await BuildRevealAsync(arena, ct) : null;
        ArenaFinalDto? final = arena.Status == ArenaStatus.Finished
            ? new ArenaFinalDto(arena.Id, arena.Title, arena.Questions.Count, Leaderboard(arena, allAnswers, null), [])
            : null;

        var board = Leaderboard(arena, allAnswers, question?.Id);
        // While a question is open, players must not learn whether an answer was right — not
        // from the per-question fields and not from a score that already jumped. The board a
        // student sees is therefore frozen at the start of the question; the reveal updates it.
        if (!isHost && arena.Status == ArenaStatus.Question)
            board = board.Select(p => p with { Score = p.Score - (p.LastPoints ?? 0), LastPoints = null, LastCorrect = null }).ToList();

        return new ArenaStateDto(
            arena.Id, arena.Title, arena.Course!.Title, arena.Group?.Name, arena.JoinCode, arena.Status,
            arena.Questions.Count, arena.CurrentQuestionIndex, isHost,
            me is null ? null : board.FirstOrDefault(b => b.Id == me.Id),
            myAnswered, board, live, reveal, final, clock.UtcNow);
    }

    private static ArenaDto ToBuilderDto(Domain.Arena.Arena arena) =>
        new(arena.Id, arena.CourseId, arena.Course?.Title ?? "", arena.GroupId, arena.Group?.Name,
            arena.Title, arena.JoinCode, arena.Status, arena.DefaultTimeLimitSeconds, arena.CurrentQuestionIndex,
            arena.Players.Count, arena.CreatedAtUtc, arena.StartedAtUtc, arena.FinishedAtUtc,
            arena.Questions.OrderBy(q => q.SortOrder).Select(q => new ArenaQuestionDto(
                q.Id, q.SortOrder, q.QuestionType, q.QuestionText, q.TimeLimitSeconds, q.Points, q.Explanation,
                q.Options.OrderBy(o => o.SortOrder).Select(o => new ArenaOptionDto(o.Id, o.OptionText, o.IsCorrect, o.SortOrder)).ToList(),
                q.TopicId, q.Topic?.Name))
            .ToList());
}

public sealed class CreateArenaRequestValidator : AbstractValidator<CreateArenaRequest>
{
    public CreateArenaRequestValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.DefaultTimeLimitSeconds).InclusiveBetween(5, 180);
    }
}

public sealed class UpdateArenaRequestValidator : AbstractValidator<UpdateArenaRequest>
{
    public UpdateArenaRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.DefaultTimeLimitSeconds).InclusiveBetween(5, 180);
    }
}

public sealed class ReplaceArenaQuestionsRequestValidator : AbstractValidator<ReplaceArenaQuestionsRequest>
{
    public ReplaceArenaQuestionsRequestValidator()
    {
        RuleFor(x => x.Questions).NotNull().Must(q => q.Count <= 50).WithMessage(_ => ValidationMessages.L(
            "An arena holds at most 50 questions.", "تتسع الساحة لـ 50 سؤالًا كحد أقصى."));
        RuleForEach(x => x.Questions).ChildRules(q =>
        {
            q.RuleFor(x => x.QuestionText).NotEmpty().MaximumLength(1000);
            q.RuleFor(x => x.Points).InclusiveBetween(100, 5000);
            q.RuleFor(x => x.TimeLimitSeconds).InclusiveBetween(5, 180).When(x => x.TimeLimitSeconds.HasValue);
            q.RuleFor(x => x.Options).Must(o => o.Count is >= 2 and <= 6).WithMessage(_ => ValidationMessages.L(
                "Each question needs 2 to 6 options.", "يحتاج كل سؤال إلى خيارين حتى 6 خيارات."));
            q.RuleFor(x => x.Options).Must(o => o.Count(x => x.IsCorrect) == 1).WithMessage(_ => ValidationMessages.L(
                "Mark exactly one option as correct.", "حدّد خيارًا واحدًا فقط كإجابة صحيحة."));
            q.RuleForEach(x => x.Options).ChildRules(o => o.RuleFor(x => x.OptionText).NotEmpty().MaximumLength(300));
        });
    }
}

public sealed class GenerateArenaQuestionsRequestValidator : AbstractValidator<GenerateArenaQuestionsRequest>
{
    public GenerateArenaQuestionsRequestValidator()
    {
        RuleFor(x => x.Topic).NotEmpty().MaximumLength(200);
        RuleFor(x => x.QuestionCount).InclusiveBetween(1, 20);
        RuleFor(x => x.Difficulty).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Language).NotEmpty().MaximumLength(5);
    }
}
