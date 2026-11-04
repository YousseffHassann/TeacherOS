using Microsoft.Extensions.Options;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.QuestionBank;
using Xunit;

namespace TeacherOS.UnitTests;

public class ExamServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly ExamService _service;
    private readonly FakeFileStorage _storage = new();
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Subject _subject;
    private readonly Course _course;

    public ExamServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        _subject = new Subject { TenantId = _tenantId, Name = "Biology" };
        _course = new Course { TenantId = _tenantId, SubjectId = _subject.Id, Title = "Grade 11 Biology" };
        _db.Context.AddRange(_subject, _course);
        _db.Context.SaveChanges();

        _service = new ExamService(
            _db.Repo<Exam>(), _db.Repo<ExamQuestion>(), _db.Repo<ExamQuestionImage>(), _db.Repo<Course>(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<ExamAttempt>(),
            _db.Repo<Question>(),
            new TeacherOS.Application.Mastery.TopicService(_db.Repo<Topic>(), _db.Repo<Course>()),
            new QuestionImageFileCleaner(_db.Repo<QuestionImage>(), _db.Repo<ExamQuestionImage>(), _storage),
            _storage, new FakeStreamTokenService(),
            _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId },
            new ExamPayloadValidator(), _clock, Options.Create(new AppOptions()));
    }

    private ExamPayload Payload(params ExamQuestionPayload[] questions) => new(
        _course.Id, null, "Midterm", null, 90,
        new DateTime(2026, 7, 31, 2, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 7, 31, 4, 0, 0, DateTimeKind.Utc),
        AssessmentStatus.Published, questions);

    private static ExamQuestionPayload TrueFalse(string text) =>
        new(QuestionType.TrueFalse, text, 1, "true", null, []);

    /// <summary>Seeds a bank question holding one figure whose file exists in the fake storage.</summary>
    private QuestionImage AddBankImage(Guid? tenantId = null, string? caption = "The figure")
    {
        var question = new Question
        {
            TenantId = tenantId ?? _tenantId, SubjectId = _subject.Id,
            QuestionText = $"Bank {Guid.NewGuid():N}"
        };
        var image = new QuestionImage
        {
            StoragePath = $"question-images/{Guid.NewGuid():N}.png",
            Caption = caption,
            DisplayOrder = 1
        };
        question.Images.Add(image);
        _db.Context.Questions.Add(question);
        _db.Context.SaveChanges();
        _storage.Files[image.StoragePath] = [1, 2, 3];
        return image;
    }

    [Fact]
    public async Task Update_CanAddQuestionsToExamCreatedWithoutAny()
    {
        // Regression: new questions added via the tracked exam's navigation were
        // tracked as Modified (client-generated ids) — UPDATE hit 0 rows and threw.
        var created = await _service.CreateAsync(Payload());

        var updated = await _service.UpdateAsync(created.Id, Payload(TrueFalse("نانانان")));

        var question = Assert.Single(updated.Questions);
        Assert.Equal(QuestionType.TrueFalse, question.QuestionType);
        Assert.Equal("نانانان", question.QuestionText);
    }

    [Fact]
    public async Task Update_ReplacesExistingQuestions()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("old question")));

        var updated = await _service.UpdateAsync(
            created.Id, Payload(TrueFalse("first"), TrueFalse("second")));

        Assert.Equal(2, updated.Questions.Count);
        Assert.DoesNotContain(updated.Questions, q => q.QuestionText == "old question");
        // The replaced question is really gone, not orphaned.
        Assert.Equal(2, _db.Context.ExamQuestions.Count());
    }

    [Fact]
    public async Task Create_WithBankImageIds_SnapshotsImageRows()
    {
        var bankImage = AddBankImage();

        var created = await _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [bankImage.Id] }));

        var question = Assert.Single(created.Questions);
        var image = Assert.Single(question.Images);
        Assert.NotEqual(bankImage.Id, image.Id); // a fresh exam-side snapshot row, not the bank row
        Assert.Equal("The figure", image.Caption);
        Assert.Equal(
            $"/api/v1/exams/question-images/{image.Id}/stream?token={FakeStreamTokenService.TokenFor(image.Id)}",
            image.Url);

        var row = Assert.Single(_db.Context.ExamQuestionImages.ToList());
        Assert.Equal(image.Id, row.Id);
        Assert.Equal(bankImage.StoragePath, row.StoragePath); // path copied, FILE shared
    }

    [Fact]
    public async Task Create_UnknownOrForeignTenantImageId_Throws()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [Guid.NewGuid()] })));

        // A bank image of another tenant is invisible through the filtered parent question.
        var foreignImage = AddBankImage(tenantId: Guid.NewGuid());
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [foreignImage.Id] })));

        Assert.Equal(0, _db.Context.ExamQuestionImages.Count());
    }

    [Fact]
    public async Task Create_MoreThanFourImagesOnOneQuestion_Throws()
    {
        var ids = Enumerable.Range(0, 5).Select(_ => AddBankImage().Id).ToList();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = ids })));
    }

    [Fact]
    public async Task Update_EchoedExamImageIds_PreserveTheSnapshot()
    {
        var bankImage = AddBankImage();
        var created = await _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [bankImage.Id] }));
        var examImageId = created.Questions.Single().Images.Single().Id;

        // The edit form echoes the exam's OWN image ids back (the bank rows may be long gone).
        var updated = await _service.UpdateAsync(
            created.Id, Payload(TrueFalse("edited") with { ImageIds = [examImageId] }));

        var image = Assert.Single(Assert.Single(updated.Questions).Images);
        Assert.Equal("The figure", image.Caption);
        var row = Assert.Single(_db.Context.ExamQuestionImages.ToList());
        Assert.Equal(bankImage.StoragePath, row.StoragePath);
        Assert.True(_storage.Exists(bankImage.StoragePath)); // still referenced — never deleted
    }

    [Fact]
    public async Task Update_DroppedImage_DeletesFileOnlyWhenUnreferenced()
    {
        var bankImage = AddBankImage();
        var path = bankImage.StoragePath;
        var created = await _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [bankImage.Id] }));

        // Dropping the exam's reference while the bank still holds one keeps the shared file.
        await _service.UpdateAsync(created.Id, Payload(TrueFalse("no image")));
        Assert.Equal(0, _db.Context.ExamQuestionImages.Count());
        Assert.True(_storage.Exists(path));

        // Re-attach, then remove the bank row so the exam holds the LAST reference…
        await _service.UpdateAsync(created.Id, Payload(TrueFalse("q") with { ImageIds = [bankImage.Id] }));
        _db.Context.QuestionImages.Remove(bankImage);
        _db.Context.SaveChanges();

        // …now dropping it must reclaim the file.
        await _service.UpdateAsync(created.Id, Payload(TrueFalse("done")));
        Assert.False(_storage.Exists(path));
        Assert.Contains(path, _storage.Deleted);
    }

    [Fact]
    public async Task Delete_RemovesImageRows_AndReclaimsUnreferencedFiles()
    {
        var bankImage = AddBankImage();
        var path = bankImage.StoragePath;
        var created = await _service.CreateAsync(Payload(TrueFalse("q") with { ImageIds = [bankImage.Id] }));
        _db.Context.QuestionImages.Remove(bankImage); // the exam snapshot holds the last reference
        _db.Context.SaveChanges();

        await _service.DeleteAsync(created.Id);

        Assert.Equal(0, _db.Context.ExamQuestionImages.Count());
        Assert.False(_storage.Exists(path));
    }

    private static FileUpload Upload(string fileName = "circuit.png", long? length = null, int bytes = 128) =>
        new(new MemoryStream(new byte[bytes]), fileName, "image/png", length ?? bytes);

    [Fact]
    public async Task AddQuestionImage_StoresFileAndRow_ReturnsTokenedUrl()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("q")));
        var questionId = created.Questions.Single().Id;

        var dto = await _service.AddQuestionImageAsync(created.Id, questionId, Upload(), "  The circuit  ");

        Assert.Equal("The circuit", dto.Caption); // trimmed
        Assert.Equal(1, dto.DisplayOrder);
        Assert.Equal(
            $"/api/v1/exams/question-images/{dto.Id}/stream?token={FakeStreamTokenService.TokenFor(dto.Id)}",
            dto.Url);

        var row = Assert.Single(_db.Context.ExamQuestionImages.ToList());
        Assert.Equal(dto.Id, row.Id);
        Assert.Equal(questionId, row.ExamQuestionId);
        Assert.StartsWith("question-images/", row.StoragePath);
        Assert.True(_storage.Exists(row.StoragePath));

        // A second figure appends after the first.
        var second = await _service.AddQuestionImageAsync(created.Id, questionId, Upload("gates.jpg"), null);
        Assert.Equal(2, second.DisplayOrder);
    }

    [Fact]
    public async Task AddQuestionImage_AfterAnAttempt_IsFrozen()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("q")));
        var questionId = created.Questions.Single().Id;
        _db.Context.Add(new ExamAttempt
        {
            TenantId = _tenantId, ExamId = created.Id, StudentId = Guid.NewGuid(),
            StartedAtUtc = new DateTime(2026, 7, 31, 3, 0, 0, DateTimeKind.Utc)
        });
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddQuestionImageAsync(created.Id, questionId, Upload(), null));
        Assert.Equal(0, _db.Context.ExamQuestionImages.Count());
    }

    [Fact]
    public async Task AddQuestionImage_BadExtensionSizeOrCap_Throws()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("q")));
        var questionId = created.Questions.Single().Id;

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddQuestionImageAsync(created.Id, questionId, Upload("payload.svg"), null));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddQuestionImageAsync(created.Id, questionId, Upload(length: 0), null));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddQuestionImageAsync(created.Id, questionId, Upload(length: 5 * 1024 * 1024 + 1), null));

        for (var i = 0; i < 4; i++)
            await _service.AddQuestionImageAsync(created.Id, questionId, Upload($"f{i}.png"), null);
        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.AddQuestionImageAsync(created.Id, questionId, Upload("one-too-many.png"), null));
    }

    [Fact]
    public async Task AddQuestionImage_WrongExamOrForeignTenant_Throws()
    {
        var created = await _service.CreateAsync(Payload(TrueFalse("q")));
        var questionId = created.Questions.Single().Id;
        var other = await _service.CreateAsync(Payload(TrueFalse("other")));

        // The question must belong to the addressed exam…
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.AddQuestionImageAsync(other.Id, questionId, Upload(), null));

        // …and a foreign tenant's exam is invisible through the filtered exam query.
        var foreign = new Exam { TenantId = Guid.NewGuid(), CourseId = _course.Id, Title = "Foreign" };
        var foreignQuestion = new ExamQuestion
        {
            ExamId = foreign.Id, QuestionType = QuestionType.TrueFalse,
            QuestionText = "fq", CorrectAnswer = "true", SortOrder = 1
        };
        foreign.Questions.Add(foreignQuestion);
        _db.Context.Add(foreign);
        _db.Context.SaveChanges();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.AddQuestionImageAsync(foreign.Id, foreignQuestion.Id, Upload(), null));
    }

    // --- Structured question types (Ordering / Labeling) ---

    private static ExamQuestionPayload Ordering(params string[] items) =>
        new(QuestionType.Ordering, "Arrange these.", 3, null, null,
            items.Select(i => new ExamOptionPayload(i, false)).ToList());

    private static ExamQuestionPayload Labeling(bool typed, params ExamOptionPayload[] options) =>
        new(QuestionType.Labeling, "Name the pins.", 3, null, null, options, TypedLabels: typed);

    [Fact]
    public async Task Create_Ordering_KeepsThePayloadOrderAsTheAnswerKey()
    {
        var exam = await _service.CreateAsync(Payload(Ordering("Egg", "Larva", "Pupa", "Adult")));

        var question = Assert.Single(exam.Questions);
        Assert.Equal(QuestionType.Ordering, question.QuestionType);
        Assert.Equal(["Egg", "Larva", "Pupa", "Adult"], question.Options.OrderBy(o => o.SortOrder).Select(o => o.OptionText));
    }

    [Fact]
    public async Task Create_Ordering_NeedsAtLeastTwoDifferentItems()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.CreateAsync(Payload(Ordering("Only one"))));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.CreateAsync(Payload(Ordering("Same", "Same"))));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => _service.CreateAsync(Payload(Ordering("First", " "))));
    }

    [Fact]
    public async Task Create_Labeling_StoresPins_AndMarksOnlyPinsAsCorrect()
    {
        var exam = await _service.CreateAsync(Payload(Labeling(typed: false,
            new ExamOptionPayload("Cairo", false, 52.5m, 20m),   // client flag is ignored: a pin is an answer
            new ExamOptionPayload("Luxor", true))));             // …and a distractor never is

        var question = Assert.Single(exam.Questions);
        var pin = question.Options.Single(o => o.OptionText == "Cairo");
        Assert.True(pin.IsCorrect);
        Assert.Equal((52.5m, 20m), (pin.PinX, pin.PinY));
        var distractor = question.Options.Single(o => o.OptionText == "Luxor");
        Assert.False(distractor.IsCorrect);
        Assert.Null(distractor.PinX);
    }

    [Fact]
    public async Task Create_TypedLabeling_DropsDistractors()
    {
        var exam = await _service.CreateAsync(Payload(Labeling(typed: true,
            new ExamOptionPayload("Cairo", false, 52.5m, 20m),
            new ExamOptionPayload("Luxor", false))));

        var question = Assert.Single(exam.Questions);
        Assert.True(question.TypedLabels);
        Assert.Equal(["Cairo"], question.Options.Select(o => o.OptionText));
    }

    [Fact]
    public async Task Create_Labeling_NeedsAPinInsideTheImage()
    {
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.CreateAsync(Payload(Labeling(typed: false, new ExamOptionPayload("No pin at all", false)))));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _service.CreateAsync(Payload(Labeling(typed: false, new ExamOptionPayload("Off the map", false, 120m, 50m)))));
    }

    [Fact]
    public async Task Create_PinCoordinatesOnOtherTypes_AreDropped()
    {
        var exam = await _service.CreateAsync(Payload(new ExamQuestionPayload(
            QuestionType.Mcq, "Pick one.", 1, null, null,
            [new ExamOptionPayload("A", true, 10m, 10m), new ExamOptionPayload("B", false)])));

        Assert.All(Assert.Single(exam.Questions).Options, o => Assert.Null(o.PinX));
    }

    public void Dispose() => _db.Dispose();
}
