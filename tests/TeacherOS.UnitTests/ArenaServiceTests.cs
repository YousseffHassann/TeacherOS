using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Records every push so tests can assert the room was told.</summary>
public sealed class FakeArenaRealtimeNotifier : IArenaRealtimeNotifier
{
    public List<string> Events { get; } = [];
    public List<ArenaAudience> Audiences { get; } = [];
    public ArenaRevealDto? LastReveal { get; private set; }
    public ArenaFinalDto? LastFinal { get; private set; }
    public ArenaLiveQuestionDto? LastQuestion { get; private set; }

    public Task LobbyUpdatedAsync(ArenaAudience audience, ArenaLobbyDto lobby, CancellationToken ct = default)
    { Events.Add("lobby"); Audiences.Add(audience); return Task.CompletedTask; }
    public Task QuestionStartedAsync(ArenaAudience audience, ArenaLiveQuestionDto question, CancellationToken ct = default)
    { Events.Add("question"); Audiences.Add(audience); LastQuestion = question; return Task.CompletedTask; }
    public Task AnswerCountChangedAsync(ArenaAudience audience, ArenaAnswerCountDto count, CancellationToken ct = default)
    { Events.Add("answers"); Audiences.Add(audience); return Task.CompletedTask; }
    public Task RevealedAsync(ArenaAudience audience, ArenaRevealDto reveal, CancellationToken ct = default)
    { Events.Add("reveal"); Audiences.Add(audience); LastReveal = reveal; return Task.CompletedTask; }
    public Task FinishedAsync(ArenaAudience audience, ArenaFinalDto final, CancellationToken ct = default)
    { Events.Add("finished"); Audiences.Add(audience); LastFinal = final; return Task.CompletedTask; }
}

public sealed class FakeAiToolsService : IAiToolsService
{
    public GenerateExamRequest? LastRequest { get; private set; }

    public Task<GeneratedExamDto> GenerateExamAsync(GenerateExamRequest request, CancellationToken ct = default)
    {
        LastRequest = request;
        var questions = new List<ExamQuestionPayload>
        {
            new(QuestionType.Mcq, "What is 2+2?", 1, null, "Arithmetic.",
                [new("4", true), new("3", false), new("5", false), new("22", false)]),
            new(QuestionType.TrueFalse, "Zero is even.", 1, "true", null, []),
            new(QuestionType.Essay, "Explain division.", 5, "Sharing equally.", null, []),
            new(QuestionType.ShortAnswer, "Name a prime.", 1, "2", null, [])
        };
        return Task.FromResult(new GeneratedExamDto(Guid.NewGuid(), "fake", questions, "{}"));
    }

    public Task<GeneratedTextDto> GenerateHomeworkAsync(GenerateHomeworkRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<GeneratedTextDto> GenerateSummaryAsync(GenerateSummaryRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<GeneratedTextDto> GenerateParentMessageAsync(GenerateParentMessageRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<GeneratedTextDto> GenerateInsightAsync(GenerateInsightRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<PagedResult<AiHistoryItemDto>> GetHistoryAsync(int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
}

public class ArenaServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _currentUser;
    private readonly FakeArenaRealtimeNotifier _realtime = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly FakeAiToolsService _ai = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _teacherUserId = Guid.NewGuid();
    private readonly Course _course;
    private readonly Group _groupA;
    private readonly Group _groupB;
    private readonly Student _ali;    // group A
    private readonly Student _mona;   // group A
    private readonly Student _omar;   // group B

    public ArenaServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var subject = new Subject { TenantId = _tenantId, Name = "Math" };
        _course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Algebra", GradeLevel = "Grade 9" };
        _groupA = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "A" };
        _groupB = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "B" };
        _ali = NewStudent("Ali", "Ahmed", "علي", "أحمد");
        _mona = NewStudent("Mona", "Said", "منى", "سعيد");
        _omar = NewStudent("Omar", "Zaki", "عمر", "زكي");
        _db.Context.AddRange(subject, _course, _groupA, _groupB, _ali, _mona, _omar);
        _db.Context.GroupStudents.AddRange(
            new GroupStudent { GroupId = _groupA.Id, StudentId = _ali.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _groupA.Id, StudentId = _mona.Id, EnrolledAtUtc = _clock.UtcNow },
            new GroupStudent { GroupId = _groupB.Id, StudentId = _omar.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _currentUser = new FakeCurrentUser { UserId = _teacherUserId, TenantId = _tenantId, Roles = [RoleNames.Teacher] };
    }

    private Student NewStudent(string first, string last, string firstAr, string lastAr) => new()
    {
        TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = first, LastName = last,
        FirstNameAr = firstAr, LastNameAr = lastAr, EnrollmentDateUtc = _clock.UtcNow
    };

    private ArenaService Service() => new(
        _db.Repo<Domain.Arena.Arena>(), _db.Repo<ArenaQuestion>(), _db.Repo<ArenaPlayer>(), _db.Repo<ArenaAnswer>(),
        _db.Repo<StudentXpEvent>(), _db.Repo<Course>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.Repo<Student>(),
        _db.Repo<Exam>(), _db.Repo<Question>(), new TeacherOS.Application.Mastery.TopicService(_db.Repo<Topic>(), _db.Repo<Course>()), _ai, _notifications, _realtime, _db.UnitOfWork, _currentUser, _clock,
        new CreateArenaRequestValidator(), new UpdateArenaRequestValidator(),
        new ReplaceArenaQuestionsRequestValidator(), new GenerateArenaQuestionsRequestValidator());

    [Fact]
    public async Task Challenges_scope_scores_and_freeze_at_close()
    {
        var svc = new ChallengeService(_db.Repo<XpChallenge>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(),
            _db.Repo<StudentXpEvent>(), _currentUser, _clock, _db.UnitOfWork);
        var request = new PublishChallenge(_groupA.Id, "Orbit", "Navigator", 20);
        var ct = CancellationToken.None;
        _clock.UtcNow = _clock.UtcNow.AddMinutes(2);
        var id = await svc.PublishAsync(request, ct);
        foreach (var offset in new[] { -1, 0, 1 })
            _db.Context.StudentXpEvents.Add(new StudentXpEvent
            {
                TenantId = _tenantId, StudentId = _ali.Id, Points = 20,
                Source = XpSource.ArenaPlayed, CreatedAtUtc = _clock.UtcNow.AddMinutes(offset)
            });
        await _db.Context.SaveChangesAsync(ct);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await svc.CloseAsync(id, ct);
        var board = Assert.Single(await svc.ListAsync(ct));
        Assert.Equal(2, board.Scores.Length);
        Assert.Equal(20, board.Scores[0].Points);
        AsStudent(_mona);
        Assert.Equal(0, Assert.Single(Assert.Single(await svc.ListAsync(ct)).Scores).Points);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => svc.PublishAsync(request, ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => svc.CloseAsync(id, ct));
        AsStudent(_omar);
        Assert.Empty(await svc.ListAsync(ct));
    }

    private XpService Xp() => new(
        _db.Repo<StudentXpEvent>(), _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.Repo<Group>(),
        _db.Repo<ArenaPlayer>(), _db.Repo<Parent>(), _db.Repo<StudentParent>(), _currentUser);

    private void AsTeacher() { _currentUser.UserId = _teacherUserId; _currentUser.Roles = [RoleNames.Teacher]; }
    private void AsStudent(Student s) { _currentUser.UserId = s.UserId; _currentUser.Roles = [RoleNames.Student]; }

    private static ArenaQuestionPayload Mcq(string text, int correctIndex = 0, int? seconds = null) => new(
        ArenaQuestionType.Mcq, text,
        Enumerable.Range(0, 4).Select(i => new ArenaOptionPayload($"Option {i}", i == correctIndex)).ToList(),
        seconds);

    /// <summary>A group-A game with three MCQs, lobby open.</summary>
    private async Task<ArenaDto> OpenGameAsync(int questionCount = 3, Guid? groupId = null)
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, groupId ?? _groupA.Id, "Friday Arena", 20));
        arena = await svc.ReplaceQuestionsAsync(arena.Id, new ReplaceArenaQuestionsRequest(
            Enumerable.Range(1, questionCount).Select(i => Mcq($"Q{i}")).ToList()));
        await svc.OpenLobbyAsync(arena.Id);
        return await svc.GetAsync(arena.Id);
    }

    private static Guid Correct(ArenaDto arena, int index) =>
        arena.Questions[index].Options.Single(o => o.IsCorrect).Id;

    private static Guid Wrong(ArenaDto arena, int index) =>
        arena.Questions[index].Options.First(o => !o.IsCorrect).Id;

    // -----------------------------------------------------------------------
    // Builder
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Create_AssignsSixDigitJoinCode_AndDraftStatus()
    {
        AsTeacher();
        var arena = await Service().CreateAsync(new CreateArenaRequest(_course.Id, _groupA.Id, "  Warm-up  "));

        Assert.Equal("Warm-up", arena.Title);
        Assert.Equal(ArenaStatus.Draft, arena.Status);
        Assert.Matches("^[0-9]{6}$", arena.JoinCode);
        Assert.Equal("Algebra", arena.CourseTitle);
        Assert.Equal("A", arena.GroupName);
    }

    [Fact]
    public async Task Create_RejectsGroupOfAnotherCourse()
    {
        AsTeacher();
        var other = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Physics" };
        _db.Context.Add(other);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ConflictException>(() =>
            Service().CreateAsync(new CreateArenaRequest(other.Id, _groupA.Id, "Mismatch")));
    }

    [Fact]
    public async Task ReplaceQuestions_RequiresExactlyOneCorrectOption()
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "Bad"));
        var twoCorrect = new ArenaQuestionPayload(ArenaQuestionType.Mcq, "Q",
            [new("a", true), new("b", true), new("c", false)]);

        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            svc.ReplaceQuestionsAsync(arena.Id, new ReplaceArenaQuestionsRequest([twoCorrect])));
    }

    [Fact]
    public async Task ReplaceQuestions_TrueFalse_NormalizesToTwoOptions()
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "TF"));
        arena = await svc.ReplaceQuestionsAsync(arena.Id, new ReplaceArenaQuestionsRequest([
            new ArenaQuestionPayload(ArenaQuestionType.TrueFalse, "Zero is even.", [new("True", true), new("False", false)])]));

        var q = Assert.Single(arena.Questions);
        Assert.Equal(2, q.Options.Count);
        Assert.True(q.Options[0].IsCorrect);
        Assert.Equal("True", q.Options[0].OptionText);
    }

    [Fact]
    public async Task ImportFromExam_TakesOnlyMcqAndTrueFalse()
    {
        AsTeacher();
        var exam = new Exam { TenantId = _tenantId, CourseId = _course.Id, Title = "Midterm" };
        var mcq = new ExamQuestion { ExamId = exam.Id, QuestionType = QuestionType.Mcq, QuestionText = "Pick", SortOrder = 0 };
        mcq.Options.Add(new ExamOption { ExamQuestionId = mcq.Id, OptionText = "Right", IsCorrect = true, SortOrder = 0 });
        mcq.Options.Add(new ExamOption { ExamQuestionId = mcq.Id, OptionText = "Wrong", IsCorrect = false, SortOrder = 1 });
        var tf = new ExamQuestion { ExamId = exam.Id, QuestionType = QuestionType.TrueFalse, QuestionText = "Sky is blue", CorrectAnswer = "true", SortOrder = 1 };
        var essay = new ExamQuestion { ExamId = exam.Id, QuestionType = QuestionType.Essay, QuestionText = "Discuss", SortOrder = 2 };
        exam.Questions.Add(mcq); exam.Questions.Add(tf); exam.Questions.Add(essay);
        _db.Context.Add(exam);
        _db.Context.SaveChanges();

        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "From exam"));
        arena = await svc.ImportFromExamAsync(arena.Id, exam.Id);

        Assert.Equal(2, arena.Questions.Count);
        Assert.Equal(ArenaQuestionType.Mcq, arena.Questions[0].QuestionType);
        Assert.Equal(ArenaQuestionType.TrueFalse, arena.Questions[1].QuestionType);
        Assert.True(arena.Questions[1].Options.Single(o => o.IsCorrect).OptionText == "True");
    }

    [Fact]
    public async Task ImportFromBank_KeepsPickOrder_AndSkipsOpenFormats()
    {
        AsTeacher();
        var subjectId = _db.Context.Subjects.Single().Id;
        var essay = new Question { TenantId = _tenantId, SubjectId = subjectId, QuestionText = "Essay", QuestionType = BankQuestionType.Essay };
        var mcq = new Question { TenantId = _tenantId, SubjectId = subjectId, QuestionText = "Bank MCQ", QuestionType = BankQuestionType.Mcq };
        mcq.Choices.Add(new QuestionChoice { QuestionId = mcq.Id, ChoiceText = "yes", IsCorrect = true, DisplayOrder = 0 });
        mcq.Choices.Add(new QuestionChoice { QuestionId = mcq.Id, ChoiceText = "no", IsCorrect = false, DisplayOrder = 1 });
        var tf = new Question { TenantId = _tenantId, SubjectId = subjectId, QuestionText = "Bank TF", QuestionType = BankQuestionType.TrueFalse, CorrectAnswer = "false" };
        _db.Context.AddRange(essay, mcq, tf);
        _db.Context.SaveChanges();

        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "From bank"));
        arena = await svc.ImportFromBankAsync(arena.Id, new ImportFromBankRequest([tf.Id, essay.Id, mcq.Id]));

        Assert.Equal(["Bank TF", "Bank MCQ"], arena.Questions.Select(q => q.QuestionText).ToArray());
        Assert.Equal("False", arena.Questions[0].Options.Single(o => o.IsCorrect).OptionText);
    }

    [Fact]
    public async Task Generate_UsesCourseSubjectAndGrade_AndKeepsTapFormatsOnly()
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "AI"));
        arena = await svc.GenerateQuestionsAsync(arena.Id, new GenerateArenaQuestionsRequest("Fractions", 5, "Medium", "ar"));

        Assert.Equal(2, arena.Questions.Count); // essay + short answer dropped
        Assert.NotNull(_ai.LastRequest);
        Assert.Equal("Math", _ai.LastRequest!.Subject);
        Assert.Equal("Grade 9", _ai.LastRequest.GradeLevel);
        Assert.Equal(["Mcq", "TrueFalse"], _ai.LastRequest.QuestionTypes);
        Assert.Equal("ar", _ai.LastRequest.Language);
    }

    [Fact]
    public async Task OpenLobby_RequiresAQuestion()
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "Empty"));

        await Assert.ThrowsAsync<ConflictException>(() => svc.OpenLobbyAsync(arena.Id));
    }

    [Fact]
    public async Task Questions_LockOnceTheGameStarted()
    {
        var arena = await OpenGameAsync();
        var svc = Service();
        await svc.NextQuestionAsync(arena.Id);

        await Assert.ThrowsAsync<ConflictException>(() =>
            svc.ReplaceQuestionsAsync(arena.Id, new ReplaceArenaQuestionsRequest([Mcq("late edit")])));
    }

    [Fact]
    public async Task StudentCannotUseBuilderEndpoints()
    {
        AsStudent(_ali);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().ListAsync());
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            Service().CreateAsync(new CreateArenaRequest(_course.Id, null, "Nope")));
    }

    // -----------------------------------------------------------------------
    // Joining
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Join_ByCode_SeatsEnrolledStudent_AndPushesLobby()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);

        var state = await Service().JoinAsync(new JoinArenaRequest($" {arena.JoinCode[..3]}-{arena.JoinCode[3..]} "));

        Assert.Equal(ArenaStatus.Lobby, state.Status);
        Assert.NotNull(state.Me);
        Assert.Equal("Ali Ahmed", state.Me!.Name);
        Assert.Equal("علي أحمد", state.Me.NameAr);
        Assert.False(state.IsHost);
        Assert.Contains("lobby", _realtime.Events);
        // The push reaches the host and the player.
        Assert.Contains(_teacherUserId, _realtime.Audiences.Last().UserIds);
        Assert.Contains(_ali.UserId!.Value, _realtime.Audiences.Last().UserIds);
    }

    [Fact]
    public async Task Join_Twice_IsIdempotent()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);
        var svc = Service();
        await svc.JoinByIdAsync(arena.Id);
        var state = await svc.JoinByIdAsync(arena.Id);

        Assert.Single(state.Players);
        Assert.Equal(1, _db.Context.ArenaPlayers.Count());
    }

    [Fact]
    public async Task Join_RefusesStudentFromAnotherGroup()
    {
        var arena = await OpenGameAsync();
        AsStudent(_omar);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().JoinByIdAsync(arena.Id));
    }

    [Fact]
    public async Task Join_CourseWideGame_AcceptsAnyGroupOfTheCourse()
    {
        AsTeacher();
        var svc = Service();
        var arena = await svc.CreateAsync(new CreateArenaRequest(_course.Id, null, "Course-wide"));
        await svc.ReplaceQuestionsAsync(arena.Id, new ReplaceArenaQuestionsRequest([Mcq("Q1")]));
        await svc.OpenLobbyAsync(arena.Id);

        AsStudent(_omar);
        var state = await Service().JoinByIdAsync(arena.Id);
        Assert.NotNull(state.Me);
    }

    [Fact]
    public async Task Join_UnknownOrDraftCode_IsNotFound()
    {
        AsTeacher();
        var draft = await Service().CreateAsync(new CreateArenaRequest(_course.Id, _groupA.Id, "Draft"));
        AsStudent(_ali);

        await Assert.ThrowsAsync<NotFoundException>(() => Service().JoinAsync(new JoinArenaRequest(draft.JoinCode)));
        await Assert.ThrowsAsync<ConflictException>(() => Service().JoinAsync(new JoinArenaRequest("12")));
    }

    [Fact]
    public async Task MyOpenArenas_ListsOnlyGamesForMyGroups()
    {
        var forA = await OpenGameAsync();
        await OpenGameAsync(groupId: _groupB.Id);
        AsStudent(_ali);

        var open = await Service().GetMyOpenArenasAsync();

        var only = Assert.Single(open);
        Assert.Equal(forA.Id, only.Id);
        Assert.False(only.Joined);
    }

    // -----------------------------------------------------------------------
    // Playing
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Answer_Correct_ScoresBySpeed_AndCountsStreak()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);
        await Service().JoinByIdAsync(arena.Id);
        AsTeacher();
        var state = await Service().NextQuestionAsync(arena.Id);
        Assert.Equal(ArenaStatus.Question, state.Status);
        Assert.Equal("question", _realtime.Events.Last());
        Assert.DoesNotContain("IsCorrect", System.Text.Json.JsonSerializer.Serialize(_realtime.LastQuestion));

        AsStudent(_ali);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(5); // 5 of 20 s used → 25% of the speed range gone
        var ack = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question!.Id, Correct(arena, 0)));

        Assert.True(ack.Accepted);
        Assert.Equal(1, ack.Answered);
        var player = _db.Context.ArenaPlayers.Single();
        Assert.Equal(875, player.Score); // 1000 × (0.5 + 0.5 × 0.75)
        Assert.Equal(1, player.CurrentStreak);
        Assert.Equal(1, player.CorrectCount);
        Assert.Equal("answers", _realtime.Events.Last());
    }

    [Fact]
    public async Task Answer_Wrong_ScoresZero_AndResetsStreak()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);
        await Service().JoinByIdAsync(arena.Id);

        // Q1 right, Q2 wrong.
        AsTeacher(); var s1 = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s1.Question!.Id, Correct(arena, 0)));
        AsTeacher(); await Service().RevealAsync(arena.Id); var s2 = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); var ack = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s2.Question!.Id, Wrong(arena, 1)));

        Assert.True(ack.Accepted);
        var player = _db.Context.ArenaPlayers.Single();
        Assert.Equal(1000, player.Score);
        Assert.Equal(0, player.CurrentStreak);
        Assert.Equal(1, player.BestStreak);
        Assert.Equal(2, player.AnsweredCount);
    }

    [Fact]
    public async Task Answer_Duplicate_Late_AndClosed_AreRefusedWithoutScoring()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);
        await Service().JoinByIdAsync(arena.Id);

        // Closed: nothing on screen yet.
        var closed = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(arena.Questions[0].Id, Correct(arena, 0)));
        Assert.False(closed.Accepted);
        Assert.Equal("closed", closed.Reason);

        AsTeacher(); var state = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali);
        var first = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question!.Id, Wrong(arena, 0)));
        var dup = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question.Id, Correct(arena, 0)));
        Assert.True(first.Accepted);
        Assert.False(dup.Accepted);
        Assert.Equal("duplicate", dup.Reason);

        // Late: a second player answering after the deadline + grace.
        AsStudent(_mona);
        await Service().JoinByIdAsync(arena.Id);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(22);
        var late = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question.Id, Correct(arena, 0)));
        Assert.False(late.Accepted);
        Assert.Equal("late", late.Reason);
        Assert.Equal(1, _db.Context.ArenaAnswers.Count());
        Assert.All(_db.Context.ArenaPlayers, p => Assert.Equal(0, p.Score));
    }

    [Fact]
    public async Task Answer_WithinGrace_StillCounts()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali);
        await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var state = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(21); // 1 s past the 20 s deadline

        var ack = await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question!.Id, Correct(arena, 0)));

        Assert.True(ack.Accepted);
        Assert.Equal(500, _db.Context.ArenaPlayers.Single().Score); // floor of the speed curve
    }

    [Fact]
    public async Task Reveal_ReportsDistribution_CorrectOptions_AndRankedLeaderboard()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsStudent(_mona); await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var state = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question!.Id, Correct(arena, 0)));
        AsStudent(_mona); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question.Id, Wrong(arena, 0)));

        AsTeacher();
        var revealed = await Service().RevealAsync(arena.Id);

        Assert.Equal(ArenaStatus.Reveal, revealed.Status);
        var reveal = revealed.Reveal!;
        Assert.Equal([Correct(arena, 0)], reveal.CorrectOptionIds);
        Assert.Equal(2, reveal.Distribution.Sum(d => d.Count));
        Assert.Equal(1, reveal.Distribution.Single(d => d.IsCorrect).Count);
        Assert.False(reveal.IsLast);
        Assert.Equal("Ali Ahmed", reveal.Leaderboard[0].Name);
        Assert.Equal(1, reveal.Leaderboard[0].Rank);
        Assert.True(reveal.Leaderboard[0].LastCorrect);
        Assert.Equal(1000, reveal.Leaderboard[0].LastPoints);
        Assert.False(reveal.Leaderboard[1].LastCorrect);
        Assert.Equal(0, reveal.Leaderboard[1].LastPoints);
        Assert.Equal("reveal", _realtime.Events.Last());
    }

    [Fact]
    public async Task Next_WhileQuestionIsOpen_IsRefused_AndNextAfterLastFinishes()
    {
        var arena = await OpenGameAsync(questionCount: 1);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsTeacher();
        var svc = Service();
        await svc.NextQuestionAsync(arena.Id);
        await Assert.ThrowsAsync<ConflictException>(() => svc.NextQuestionAsync(arena.Id));

        await svc.RevealAsync(arena.Id);
        var state = await svc.NextQuestionAsync(arena.Id);

        Assert.Equal(ArenaStatus.Finished, state.Status);
        Assert.NotNull(state.Final);
        Assert.Equal("finished", _realtime.Events.Last());
    }

    [Fact]
    public async Task Finish_AwardsXp_RanksPlayers_AndTellsParents()
    {
        var arena = await OpenGameAsync(questionCount: 3);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsStudent(_mona); await Service().JoinByIdAsync(arena.Id);

        // Ali: 3/3 fast. Mona: 1/3 slower.
        for (var i = 0; i < 3; i++)
        {
            AsTeacher(); var state = await Service().NextQuestionAsync(arena.Id);
            AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question!.Id, Correct(arena, i)));
            _clock.UtcNow = _clock.UtcNow.AddSeconds(2);
            AsStudent(_mona); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(state.Question.Id, i == 0 ? Correct(arena, i) : Wrong(arena, i)));
            AsTeacher(); await Service().RevealAsync(arena.Id);
        }
        AsTeacher();
        var final = await Service().FinishAsync(arena.Id);

        Assert.Equal(ArenaStatus.Finished, final.Status);
        var ali = _db.Context.ArenaPlayers.Single(p => p.StudentId == _ali.Id);
        var mona = _db.Context.ArenaPlayers.Single(p => p.StudentId == _mona.Id);
        Assert.Equal(1, ali.FinalRank);
        Assert.Equal(2, mona.FinalRank);

        var aliEvents = _db.Context.StudentXpEvents.Where(x => x.StudentId == _ali.Id).ToList();
        Assert.Contains(aliEvents, e => e.Source == XpSource.ArenaPlayed && e.Points == XpRules.PlayedXp);
        Assert.Contains(aliEvents, e => e.Source == XpSource.ArenaCorrect && e.Points == 30 && e.Label == "3/3");
        Assert.Contains(aliEvents, e => e.Source == XpSource.ArenaChampion);
        Assert.Contains(aliEvents, e => e.Source == XpSource.ArenaPerfect);
        Assert.Contains(aliEvents, e => e.Source == XpSource.ArenaFastest && e.Label == "×3");
        Assert.DoesNotContain(aliEvents, e => e.Source == XpSource.ArenaStreak); // 3 < 5
        Assert.Equal(aliEvents.Sum(e => e.Points), ali.XpAwarded);
        Assert.All(aliEvents, e => Assert.Equal(arena.Id, e.ReferenceId));

        var monaEvents = _db.Context.StudentXpEvents.Where(x => x.StudentId == _mona.Id).ToList();
        Assert.Contains(monaEvents, e => e.Source == XpSource.ArenaPodium && e.Points == XpRules.SecondXp);
        Assert.DoesNotContain(monaEvents, e => e.Source == XpSource.ArenaPerfect);

        Assert.Equal(2, _notifications.ArenaResults.Count);
        var aliNote = _notifications.ArenaResults.Single(n => n.StudentId == _ali.Id);
        Assert.Equal((1, 2, ali.XpAwarded), (aliNote.Rank, aliNote.Players, aliNote.Xp));
        Assert.NotNull(_realtime.LastFinal);
        Assert.Equal(_ali.Id, _realtime.LastFinal!.Leaderboard[0].StudentId);
        Assert.Equal(ali.XpAwarded, _realtime.LastFinal.Leaderboard[0].XpAwarded);
    }

    [Fact]
    public async Task Finish_IdlePlayer_EarnsNothing_AndNoParentMessage()
    {
        var arena = await OpenGameAsync(questionCount: 1);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsTeacher();
        await Service().NextQuestionAsync(arena.Id);
        await Service().RevealAsync(arena.Id);
        await Service().FinishAsync(arena.Id);

        Assert.Empty(_db.Context.StudentXpEvents);
        Assert.Empty(_notifications.ArenaResults);
        Assert.Equal(1, _db.Context.ArenaPlayers.Single().FinalRank);
    }

    [Fact]
    public async Task Finish_Twice_IsIdempotent()
    {
        var arena = await OpenGameAsync(questionCount: 1);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var s = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s.Question!.Id, Correct(arena, 0)));
        AsTeacher();
        await Service().FinishAsync(arena.Id);
        var events = _db.Context.StudentXpEvents.Count();
        await Service().FinishAsync(arena.Id);

        Assert.Equal(events, _db.Context.StudentXpEvents.Count());
        Assert.Single(_notifications.ArenaResults);
    }

    [Fact]
    public async Task State_ForStudent_HidesCorrectFlags_AndTracksMyAnswer()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var hostState = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali);
        var before = await Service().GetStateAsync(arena.Id);
        Assert.False(before.MyAnswered);
        Assert.NotNull(before.Question);
        Assert.Null(before.Reveal);

        await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(hostState.Question!.Id, Correct(arena, 0)));
        var after = await Service().GetStateAsync(arena.Id);

        Assert.True(after.MyAnswered);
        Assert.Equal(1, after.Me!.AnsweredCount);
        Assert.DoesNotContain("isCorrect", System.Text.Json.JsonSerializer.Serialize(after.Question, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
    }

    [Fact]
    public async Task State_DuringQuestion_HidesOwnResultFromStudent_ButNotFromHost()
    {
        var arena = await OpenGameAsync();
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var hostState = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali);
        await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(hostState.Question!.Id, Correct(arena, 0)));

        // A reload mid-question must not tell the student they were right — not via the flag,
        // not via the points, and not via a score that already jumped.
        var mine = await Service().GetStateAsync(arena.Id);
        Assert.True(mine.MyAnswered);
        Assert.Null(mine.Me!.LastCorrect);
        Assert.Null(mine.Me.LastPoints);
        Assert.Equal(0, mine.Me.Score);
        Assert.All(mine.Players, p => Assert.Null(p.LastCorrect));

        AsTeacher();
        var host = await Service().GetStateAsync(arena.Id);
        Assert.True(host.Players.Single().LastCorrect);
        Assert.Equal(1000, host.Players.Single().Score);

        // After the reveal the student sees the truth.
        await Service().RevealAsync(arena.Id);
        AsStudent(_ali);
        var revealed = await Service().GetStateAsync(arena.Id);
        Assert.True(revealed.Me!.LastCorrect);
        Assert.Equal(1000, revealed.Me.Score);
    }

    [Fact]
    public async Task State_RefusesStudentOutsideTheGameScope()
    {
        var arena = await OpenGameAsync();
        AsStudent(_omar);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Service().GetStateAsync(arena.Id));
    }

    [Fact]
    public async Task Results_ComputeAccuracyPerQuestion()
    {
        var arena = await OpenGameAsync(questionCount: 2);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsStudent(_mona); await Service().JoinByIdAsync(arena.Id);
        AsTeacher(); var s1 = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s1.Question!.Id, Correct(arena, 0)));
        AsStudent(_mona); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s1.Question.Id, Correct(arena, 0)));
        AsTeacher(); await Service().RevealAsync(arena.Id); var s2 = await Service().NextQuestionAsync(arena.Id);
        AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s2.Question!.Id, Wrong(arena, 1)));
        AsTeacher(); await Service().RevealAsync(arena.Id); await Service().FinishAsync(arena.Id);

        var results = await Service().GetResultsAsync(arena.Id);

        Assert.Equal(2, results.PlayerCount);
        Assert.Equal(100m, results.Questions[0].AccuracyPercent);
        Assert.Equal(0m, results.Questions[1].AccuracyPercent);
        Assert.Equal(1, results.Questions[1].Answered);
        Assert.Equal(50m, results.ClassAccuracyPercent); // 2 correct of 4 possible
        Assert.Equal(_ali.Id, results.Leaderboard[0].StudentId);
    }

    // -----------------------------------------------------------------------
    // XP league
    // -----------------------------------------------------------------------

    [Fact]
    public async Task MyXp_TotalsLevelBadgesRanksAndHistory()
    {
        var arena = await OpenGameAsync(questionCount: 3);
        AsStudent(_ali); await Service().JoinByIdAsync(arena.Id);
        AsStudent(_mona); await Service().JoinByIdAsync(arena.Id);
        for (var i = 0; i < 3; i++)
        {
            AsTeacher(); var s = await Service().NextQuestionAsync(arena.Id);
            AsStudent(_ali); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s.Question!.Id, Correct(arena, i)));
            AsStudent(_mona); await Service().AnswerAsync(arena.Id, new SubmitArenaAnswerRequest(s.Question.Id, Wrong(arena, i)));
            AsTeacher(); await Service().RevealAsync(arena.Id);
        }
        AsTeacher(); await Service().FinishAsync(arena.Id);

        AsStudent(_ali);
        var xp = await Xp().GetMyXpAsync();

        // 50 played + 30 correct + 150 champion + 100 perfect + 30 fastest = 360
        Assert.Equal(360, xp.TotalXp);
        Assert.Equal(2, xp.Level);
        Assert.Equal(100, xp.LevelFloorXp);
        Assert.Equal(400, xp.NextLevelXp);
        Assert.Equal(1, xp.ArenasPlayed);
        Assert.Equal(1, xp.PodiumFinishes);
        Assert.Equal(["rookie", "champion", "perfect", "lightning"], xp.Badges.Select(b => b.Code).ToArray());
        var rank = Assert.Single(xp.GroupRanks);
        Assert.Equal((1, 2), (rank.Rank, rank.Members));
        var history = Assert.Single(xp.History);
        Assert.Equal((1, 2, 3, 360), (history.Rank, history.Players, history.CorrectCount, history.XpAwarded));

        AsStudent(_mona);
        var monaXp = await Xp().GetMyXpAsync();
        Assert.Equal(XpRules.PlayedXp + XpRules.SecondXp, monaXp.TotalXp);
        Assert.Equal(2, monaXp.GroupRanks.Single().Rank);
        Assert.Equal(["rookie", "podium"], monaXp.Badges.Select(b => b.Code).ToArray());
    }

    [Fact]
    public async Task GroupLeaderboard_OrdersByXp_AndFlagsMe()
    {
        _db.Context.StudentXpEvents.AddRange(
            new StudentXpEvent { TenantId = _tenantId, StudentId = _mona.Id, Source = XpSource.ArenaPlayed, Points = 50, CreatedAtUtc = _clock.UtcNow },
            new StudentXpEvent { TenantId = _tenantId, StudentId = _mona.Id, Source = XpSource.ArenaCorrect, Points = 70, CreatedAtUtc = _clock.UtcNow },
            new StudentXpEvent { TenantId = _tenantId, StudentId = _ali.Id, Source = XpSource.ArenaPlayed, Points = 50, CreatedAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        AsStudent(_ali);
        var board = await Xp().GetGroupLeaderboardAsync(_groupA.Id);

        Assert.Equal("A", board.GroupName);
        Assert.Equal(["Mona Said", "Ali Ahmed"], board.Entries.Select(e => e.Name).ToArray());
        Assert.Equal([1, 2], board.Entries.Select(e => e.Rank).ToArray());
        Assert.True(board.Entries[1].IsMe);
        Assert.Equal(120, board.Entries[0].Xp);
        Assert.Equal(2, board.Entries[0].Level);

        // Not my group.
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Xp().GetGroupLeaderboardAsync(_groupB.Id));
    }

    [Fact]
    public async Task StudentXp_ParentSeesOnlyLinkedChild()
    {
        var parent = new Parent { TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Hoda", LastName = "Ali" };
        _db.Context.Add(parent);
        _db.Context.Add(new StudentParent { TenantId = _tenantId, StudentId = _ali.Id, ParentId = parent.Id });
        _db.Context.SaveChanges();
        _currentUser.UserId = parent.UserId;
        _currentUser.Roles = [RoleNames.Parent];

        var card = await Xp().GetStudentXpAsync(_ali.Id);
        Assert.Equal("Ali Ahmed", card.StudentName);
        Assert.Equal(1, card.Level);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Xp().GetStudentXpAsync(_mona.Id));
    }

    public void Dispose() => _db.Dispose();
}

public class XpRulesTests
{
    [Theory]
    [InlineData(true, 1000, 0, 20, 0, 1000)]      // instant: full marks
    [InlineData(true, 1000, 10_000, 20, 0, 750)]  // half the clock: 75%
    [InlineData(true, 1000, 20_000, 20, 0, 500)]  // at the deadline: floor
    [InlineData(true, 1000, 30_000, 20, 0, 500)]  // in grace: still the floor
    [InlineData(false, 1000, 0, 20, 4, 0)]        // wrong: nothing, streak or not
    [InlineData(true, 1000, 0, 20, 3, 1300)]      // 3-streak: +30%
    [InlineData(true, 1000, 0, 20, 9, 1500)]      // bonus capped at 5 steps
    [InlineData(true, 500, 5_000, 10, 1, 425)]    // 500 × (0.5 + 0.5 × 0.5 + 0.1)
    public void QuestionPoints_FollowsSpeedAndStreakCurve(bool correct, int basePoints, int ms, int seconds, int streak, int expected) =>
        Assert.Equal(expected, XpRules.QuestionPoints(correct, basePoints, ms, seconds, streak));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(399, 2)]
    [InlineData(400, 3)]
    [InlineData(2500, 6)]
    public void Level_IsQuadratic(int xp, int level)
    {
        Assert.Equal(level, XpRules.Level(xp));
        Assert.True(XpRules.LevelFloor(level) <= xp);
        Assert.True(XpRules.NextLevelXp(level) > xp);
    }

    [Fact]
    public void Awards_ChampionWithPerfectStreakAndLightning()
    {
        var awards = XpRules.AwardsFor(rank: 1, answered: 6, correct: 6, questionCount: 6, bestStreak: 6, fastestCorrectCount: 2, "Finals");

        Assert.Equal(
            [XpSource.ArenaPlayed, XpSource.ArenaCorrect, XpSource.ArenaChampion, XpSource.ArenaPerfect, XpSource.ArenaStreak, XpSource.ArenaFastest],
            awards.Select(a => a.Source).ToArray());
        Assert.Equal(50 + 60 + 150 + 100 + 50 + 30, awards.Sum(a => a.Points));
        Assert.Equal("×2", awards.Single(a => a.Source == XpSource.ArenaFastest).Label);
    }

    [Fact]
    public void Awards_NothingForASeatThatNeverAnswered() =>
        Assert.Empty(XpRules.AwardsFor(rank: 1, answered: 0, correct: 0, questionCount: 5, bestStreak: 0, fastestCorrectCount: 0, "Idle"));

    [Fact]
    public void Awards_PerfectNeedsAtLeastThreeQuestions()
    {
        var awards = XpRules.AwardsFor(rank: 4, answered: 2, correct: 2, questionCount: 2, bestStreak: 2, fastestCorrectCount: 0, "Tiny");
        Assert.DoesNotContain(awards, a => a.Source == XpSource.ArenaPerfect);
        Assert.DoesNotContain(awards, a => a.Source is XpSource.ArenaPodium or XpSource.ArenaChampion);
    }

    [Fact]
    public void Badges_VeteranAfterTenGames_WithFirstEarnedDate()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var events = Enumerable.Range(0, 11).Select(i => (XpSource.ArenaPlayed, start.AddDays(i))).ToList();

        var badges = XpRules.Badges(events);

        var rookie = badges.Single(b => b.Code == "rookie");
        var veteran = badges.Single(b => b.Code == "veteran");
        Assert.Equal(start, rookie.FirstEarnedUtc);
        Assert.Equal(start.AddDays(9), veteran.FirstEarnedUtc);
        Assert.Equal(11, veteran.Count);
    }
}
