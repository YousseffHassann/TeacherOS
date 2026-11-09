using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Ordering, Labeling and Drawing questions: what the student is shown, how answers
/// are scored (per item) and what the review screens get back.</summary>
public class StructuredQuestionTests : IDisposable
{
    private const string Sketch = """{"v":1,"w":800,"h":500,"bg":"grid","shapes":[{"t":"line","x1":0,"y1":0,"x2":10,"y2":10}]}""";

    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly ExamAttemptService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Exam _exam;
    private readonly ExamQuestion _ordering;
    private readonly ExamOption[] _steps;
    private readonly ExamQuestion _labeling;
    private readonly ExamOption _cairo;
    private readonly ExamOption _aswan;
    private readonly ExamQuestion _drawing;

    public StructuredQuestionTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Geography" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Geography 10" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        var user = new User { TenantId = _tenantId, FirstName = "Ali", LastName = "Ahmed", Email = "ali@demo.local", PasswordHash = "x" };
        var student = new Student
        {
            TenantId = _tenantId, UserId = user.Id, FirstName = "Ali", LastName = "Ahmed",
            EnrollmentDateUtc = _clock.UtcNow
        };

        _exam = new Exam
        {
            TenantId = _tenantId, CourseId = course.Id, GroupId = group.Id,
            Title = "Map quiz", DurationMinutes = 30, Status = AssessmentStatus.Published
        };
        _steps =
        [
            new ExamOption { OptionText = "Evaporation", SortOrder = 1 },
            new ExamOption { OptionText = "Condensation", SortOrder = 2 },
            new ExamOption { OptionText = "Precipitation", SortOrder = 3 },
            new ExamOption { OptionText = "Collection", SortOrder = 4 },
        ];
        _ordering = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Ordering,
            QuestionText = "Arrange the water cycle.", Points = 4, SortOrder = 1,
        };
        foreach (var step in _steps) _ordering.Options.Add(step);

        _cairo = new ExamOption { OptionText = "القاهرة", IsCorrect = true, SortOrder = 1, PinX = 52.5m, PinY = 20m };
        _aswan = new ExamOption { OptionText = "أسوان", IsCorrect = true, SortOrder = 2, PinX = 58m, PinY = 80.25m };
        _labeling = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Labeling,
            QuestionText = "Name the cities.", Points = 3, SortOrder = 2,
            Options = { _cairo, _aswan, new ExamOption { OptionText = "الأقصر", SortOrder = 3 } }
        };
        _drawing = new ExamQuestion
        {
            ExamId = _exam.Id, QuestionType = QuestionType.Drawing,
            QuestionText = "Sketch y = x².", Points = 5, SortOrder = 3
        };
        _exam.Questions.Add(_ordering);
        _exam.Questions.Add(_labeling);
        _exam.Questions.Add(_drawing);

        _db.Context.AddRange(subject, course, group, user, student, _exam);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var studentUser = new FakeCurrentUser { TenantId = _tenantId, UserId = user.Id, Roles = [RoleNames.Student] };
        var lessonGates = new LessonGateService(
            _db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _clock);
        _service = new ExamAttemptService(
            _db.Repo<Exam>(), _db.Repo<ExamAttempt>(), _db.Repo<ExamAnswer>(),
            _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.AnswerPhotos(studentUser), _db.UnitOfWork,
            studentUser,
            new FakeStreamTokenService(),
            lessonGates, TestEntitlements.Create(_db, _clock, gates: lessonGates), new FakeNotificationService(), _clock, Options.Create(new AppOptions()));
    }

    private Guid[] CorrectOrder => _steps.Select(s => s.Id).ToArray();

    [Fact]
    public async Task Start_Ordering_ShufflesItems_NeverIntoTheAnswer_AndStaysStableOnResume()
    {
        var first = await _service.StartAsync(_exam.Id);
        var resumed = await _service.StartAsync(_exam.Id);

        var shown = first.Questions.Single(q => q.QuestionType == QuestionType.Ordering).Options.Select(o => o.Id).ToList();
        Assert.Equal(CorrectOrder.Order(), shown.Order());       // same items…
        Assert.NotEqual(CorrectOrder, shown);                    // …never already solved
        Assert.Equal(shown, resumed.Questions.Single(q => q.QuestionType == QuestionType.Ordering).Options.Select(o => o.Id));
    }

    [Fact]
    public async Task Start_Labeling_SendsNumberedPinsAndWordBank_ButNeverWhichNameGoesWhere()
    {
        var attempt = await _service.StartAsync(_exam.Id);

        var question = attempt.Questions.Single(q => q.QuestionType == QuestionType.Labeling);
        Assert.Empty(question.Options); // option ids would pair names with pins
        Assert.Equal([1, 2], question.Pins!.Select(p => p.Number));
        Assert.Equal((52.5m, 20m), (question.Pins![0].X, question.Pins[0].Y));
        Assert.Equal(new[] { "أسوان", "الأقصر", "القاهرة" }, question.WordBank!.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Start_TypedLabeling_HasNoWordBank()
    {
        _labeling.TypedLabels = true;
        _db.Context.SaveChanges();

        var question = (await _service.StartAsync(_exam.Id)).Questions.Single(q => q.QuestionType == QuestionType.Labeling);

        Assert.True(question.TypedLabels);
        Assert.Empty(question.WordBank!);
    }

    [Fact]
    public async Task Submit_Ordering_AllRight_FullMarks()
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_ordering.Id, null, null, OrderedOptionIds: CorrectOrder)
        ]));

        Assert.Equal(4m, result.TotalScore);
        Assert.Equal(AttemptStatus.Graded, result.Status);
    }

    [Fact]
    public async Task Submit_Ordering_GivesAShareOfThePointsPerItemInPlace()
    {
        await _service.StartAsync(_exam.Id);
        // First two in place, last two swapped → 2 of 4.
        Guid[] given = [_steps[0].Id, _steps[1].Id, _steps[3].Id, _steps[2].Id];
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_ordering.Id, null, null, OrderedOptionIds: given)
        ]));

        Assert.Equal(2m, result.TotalScore);
        var review = await _service.GetAttemptAsync(result.AttemptId);
        var answer = Assert.Single(review.Answers);
        Assert.False(answer.IsCorrect);
        Assert.Equal(given, JsonSerializer.Deserialize<Guid[]>(answer.AnswerData!));
        // The key comes back in the correct sequence, each position marked for the review screen.
        Assert.Equal(CorrectOrder, answer.KeyOptions!.Select(o => o.Id));
        Assert.Equal(["Evaporation", "Condensation", "Collection", "Precipitation"], answer.KeyOptions!.Select(o => o.Given));
        Assert.Equal([true, true, false, false], answer.KeyOptions!.Select(o => o.GivenCorrect));
    }

    [Fact]
    public async Task Submit_Ordering_IgnoresUnknownAndRepeatedIds()
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_ordering.Id, null, null,
                OrderedOptionIds: [_steps[0].Id, _steps[0].Id, Guid.NewGuid()])
        ]));

        Assert.Equal(1m, result.TotalScore); // only the first slot counts
    }

    [Fact]
    public async Task Submit_Labeling_ScoresPerPin_AndForgivesArabicSpellingVariants()
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_labeling.Id, null, null, PinLabels: new Dictionary<Guid, string>
            {
                [_cairo.Id] = " القاهره ",  // haa for taa marbuta — still Cairo
                [_aswan.Id] = "الأقصر",      // wrong city
            })
        ]));

        Assert.Equal(1.5m, result.TotalScore); // 1 of 2 pins × 3 points

        var answer = Assert.Single((await _service.GetAttemptAsync(result.AttemptId)).Answers);
        Assert.False(answer.IsCorrect);
        // The key lists the pins only — the distractor is not an answer to anything.
        Assert.Equal([_cairo.Id, _aswan.Id], answer.KeyOptions!.Select(o => o.Id));
        Assert.Equal([true, false], answer.KeyOptions!.Select(o => o.GivenCorrect));
        Assert.Equal("الأقصر", answer.KeyOptions![1].Given);
        var stored = JsonSerializer.Deserialize<Dictionary<Guid, string>>(answer.AnswerData!)!;
        Assert.Equal("القاهره", stored[_cairo.Id]);
    }

    [Fact]
    public async Task Submit_Drawing_WaitsForTheTeacher_ThenManualGradeFinalizes()
    {
        await _service.StartAsync(_exam.Id);
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_drawing.Id, null, null, Sketch: Sketch)
        ]));

        Assert.True(submitted.PendingManualGrading);
        Assert.Equal(AttemptStatus.Submitted, submitted.Status);

        var review = await _service.GradeAnswerAsync(submitted.AttemptId, _drawing.Id, new GradeAnswerRequest(4, "Vertex is off"));

        Assert.Equal(AttemptStatus.Graded, review.Summary.Status);
        Assert.Equal(4m, review.Summary.TotalScore);
        Assert.Equal(Sketch, Assert.Single(review.Answers).AnswerData);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<svg onload=alert(1)>")]
    [InlineData("""{"shapes":[]}""")]
    [InlineData("""["not","an","object"]""")]
    public async Task Submit_Drawing_WithoutAReadableSketch_ScoresZero_AndStoresNothing(string? sketch)
    {
        await _service.StartAsync(_exam.Id);
        var result = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([
            new SubmitAnswerItem(_drawing.Id, null, null, Sketch: sketch)
        ]));

        Assert.False(result.PendingManualGrading);
        Assert.Equal(0m, result.TotalScore);
        Assert.Null(Assert.Single((await _service.GetAttemptAsync(result.AttemptId)).Answers).AnswerData);
    }

    [Fact]
    public async Task Submit_Drawing_PhotographedFromPaper_WaitsForTheTeacher()
    {
        await _service.StartAsync(_exam.Id);
        await _service.AddAnswerPhotoAsync(_exam.Id, _drawing.Id, TestPhotos.Jpeg());

        // The pad was left empty — the drawing is on the photo.
        var submitted = await _service.SubmitAsync(_exam.Id, new SubmitAttemptRequest([]));

        Assert.True(submitted.PendingManualGrading);
        var answer = Assert.Single((await _service.GetAttemptAsync(submitted.AttemptId)).Answers);
        Assert.Null(answer.AwardedPoints);
        Assert.Null(answer.AnswerData);
        Assert.Single(answer.AnswerPhotos!);
    }

    [Fact]
    public void Sketch_OverTheSizeCap_IsRejected()
    {
        var huge = """{"shapes":[{"t":"path","d":" """ + new string('1', StructuredAnswers.MaxSketchLength) + "\"}]}";
        Assert.False(StructuredAnswers.IsValidSketch(huge));
        Assert.True(StructuredAnswers.IsValidSketch(Sketch));
    }

    [Theory]
    [InlineData("Newton", "  newton ", true)]
    [InlineData("$x^2 + 1$", "x^2+1", true)]          // formula delimiters and spacing don't matter
    [InlineData("$\\frac{1}{2}$", "$\\frac{1}{2}$", true)]
    [InlineData("sea  level", "sea level", true)]
    [InlineData("sea level", "sealevel", false)]      // outside math, words stay words
    [InlineData("مسؤول", "مسئول", false)]             // spelling is NOT folded for short answers
    [InlineData("Newton", null, false)]
    public void AnswerMatcher_ShortAnswers(string expected, string? given, bool matches) =>
        Assert.Equal(matches, AnswerMatcher.Matches(expected, given));

    [Theory]
    [InlineData("القاهرة", "القاهره", true)]
    [InlineData("أسوان", "اسوان", true)]
    [InlineData("الإسكندرية", "الاسكندريه", true)]
    [InlineData("مَكَّة", "مكه", true)]                // diacritics
    [InlineData("Nile Delta", "nile  delta", true)]
    [InlineData("القاهرة", "الجيزة", false)]
    [InlineData("القاهرة", "", false)]
    public void AnswerMatcher_Labels_FoldArabicVariants(string expected, string given, bool matches) =>
        Assert.Equal(matches, AnswerMatcher.LabelMatches(expected, given));

    public void Dispose() => _db.Dispose();
}
