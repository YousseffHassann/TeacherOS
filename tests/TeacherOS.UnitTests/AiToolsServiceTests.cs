using TeacherOS.Application.Ai;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Ai;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using TeacherOS.Infrastructure.Ai;
using TeacherOS.Infrastructure.QrCodes;
using Xunit;

namespace TeacherOS.UnitTests;

public class AiToolsServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly AiToolsService _service;

    public AiToolsServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _student = new Student { TenantId = _tenantId, FirstName = "Ali", LastName = "A", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Students.Add(_student);
        _db.Context.SaveChanges();

        var currentUser = new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher] };
        var payments = new PaymentService(
            _db.Repo<PaymentPlan>(), _db.Repo<StudentSubscription>(), _db.Repo<PaymentTransaction>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(), _db.UnitOfWork, currentUser, _clock,
            new CreatePlanRequestValidator(), new RecordPaymentRequestValidator());
        var attendance = new AttendanceService(
            _db.Repo<AttendanceSession>(), _db.Repo<AttendanceRecord>(), _db.Repo<Group>(),
            _db.Repo<GroupStudent>(), _db.UnitOfWork,
            new TeacherOS.Application.Students.StudentQrCodeService(
                _db.Repo<Student>(), _db.Repo<StudentQrCode>(), _db.Repo<Group>(), _db.UnitOfWork,
                new QrCoderImageGenerator(), payments,
                new TeacherOS.Application.Tenancy.CenterBrandingService(
                    _db.Repo<TeacherOS.Domain.Tenancy.Tenant>(), currentUser, new FakeFileStorage(), new FakeStreamTokenService(), TestImageUrls.Create(), _db.UnitOfWork),
                _clock),
            new FakeNotificationService(), payments,
            new TeacherOS.Application.Lessons.LessonWatchService(
                _db.Repo<TeacherOS.Domain.Lessons.Lesson>(),
                _db.Repo<TeacherOS.Domain.Lessons.LessonResource>(),
                _db.Repo<TeacherOS.Domain.Lessons.LessonResourceWatch>(),
                TestEntitlements.Create(_db, _clock), _db.Repo<Student>(), _db.UnitOfWork, currentUser, _clock),
            currentUser, _clock,
            new TeacherOS.Application.Notifications.WhatsAppContactsBuilder(
                _db.Repo<Student>(),
                _db.Repo<TeacherOS.Domain.Parents.StudentParent>(),
                _db.Repo<TeacherOS.Domain.Parents.Parent>(),
                _db.Repo<TeacherOS.Domain.Tenancy.Tenant>(),
                Microsoft.Extensions.Options.Options.Create(new TeacherOS.Application.Common.AppOptions())),
            new CreateAttendanceSessionRequestValidator(),
            _db.Repo<TeacherOS.Domain.Lessons.Lesson>(), _db.Repo<Student>(), TestEntitlements.Create(_db, _clock));
        var grades = new GradeService(_db.Repo<Student>(), _db.Repo<AssignmentSubmission>(), _db.Repo<ExamAttempt>());

        _service = new AiToolsService(
            new StubCompletionProvider(), _db.Repo<AiGeneration>(), _db.Repo<Student>(),
            attendance, grades, payments, _db.UnitOfWork, currentUser, _clock,
            new GenerateExamRequestValidator());
    }

    [Fact]
    public async Task GenerateExam_ParsesQuestions_AndStoresHistory()
    {
        var result = await _service.GenerateExamAsync(new GenerateExamRequest(
            "Physics", "Grade 11", "Newton's Laws", "Medium", 3, ["Mcq", "TrueFalse"], "en"));

        Assert.Equal(StubCompletionProvider.ModelName, result.ModelName);
        Assert.NotEmpty(result.Questions);
        var mcq = result.Questions.First(q => q.QuestionType == QuestionType.Mcq);
        Assert.Equal(4, mcq.Options.Count);
        Assert.Single(mcq.Options, o => o.IsCorrect);

        var history = await _service.GetHistoryAsync(1, 10);
        var item = Assert.Single(history.Items);
        Assert.Equal(AiGenerationType.Exam, item.Type);
        Assert.Equal(AiGenerationStatus.Completed, item.Status);
    }

    [Fact]
    public async Task GenerateParentMessage_UsesLiveStudentContext()
    {
        var result = await _service.GenerateParentMessageAsync(new GenerateParentMessageRequest(
            _student.Id, "MissingHomework", "Professional", "Missed two assignments", "en"));

        Assert.False(string.IsNullOrWhiteSpace(result.Text));
        var history = await _service.GetHistoryAsync(1, 10);
        Assert.Contains(history.Items, i => i.Type == AiGenerationType.ParentMessage);
    }

    [Fact]
    public async Task GenerateParentMessage_UnknownStudent_Throws()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.GenerateParentMessageAsync(new GenerateParentMessageRequest(
                Guid.NewGuid(), "Praise", "Warm", null, "en")));
    }

    [Theory]
    [InlineData("{\"questions\":[{\"questionType\":\"Essay\",\"questionText\":\"Explain.\",\"points\":5,\"correctAnswer\":null,\"explanation\":null,\"options\":[]}]}")]
    [InlineData("```json\n{\"questions\":[{\"questionType\":\"Essay\",\"questionText\":\"Explain.\",\"points\":5,\"correctAnswer\":null,\"explanation\":null,\"options\":[]}]}\n```")]
    public void ParseExamJson_HandlesPlainAndFencedJson(string payload)
    {
        var questions = AiToolsService.ParseExamJson(payload);
        var question = Assert.Single(questions);
        Assert.Equal(QuestionType.Essay, question.QuestionType);
        Assert.Equal(5, question.Points);
    }

    [Fact]
    public void ParseExamJson_InvalidJson_ThrowsFriendlyError()
    {
        var ex = Assert.Throws<ConflictException>(() => AiToolsService.ParseExamJson("not json at all"));
        Assert.Contains("not valid exam JSON", ex.Message);
    }

    [Fact]
    public void ParseExamJson_NormalizesTypeSpellings()
    {
        var questions = AiToolsService.ParseExamJson(
            "{\"questions\":[{\"questionType\":\"true_false\",\"questionText\":\"X?\",\"points\":1,\"correctAnswer\":\"true\",\"explanation\":null,\"options\":[]}]}");
        Assert.Equal(QuestionType.TrueFalse, questions.Single().QuestionType);
    }

    [Fact]
    public void ParseExamJson_Ordering_KeepsItemsInTheGivenSequence()
    {
        var questions = AiToolsService.ParseExamJson(
            "{\"questions\":[{\"questionType\":\"Ordering\",\"questionText\":\"Arrange.\",\"points\":2,\"correctAnswer\":null," +
            "\"options\":[{\"optionText\":\"First\",\"isCorrect\":false},{\"optionText\":\"Second\",\"isCorrect\":false}]}]}");

        var question = questions.Single();
        Assert.Equal(QuestionType.Ordering, question.QuestionType);
        Assert.Equal(["First", "Second"], question.Options.Select(o => o.OptionText));
    }

    [Fact]
    public void ParseExamJson_OrderingWithoutEnoughItems_FallsBackToEssay()
    {
        var questions = AiToolsService.ParseExamJson(
            "{\"questions\":[{\"questionType\":\"Ordering\",\"questionText\":\"Arrange.\",\"points\":2," +
            "\"options\":[{\"optionText\":\"Only one\",\"isCorrect\":false},{\"optionText\":\" \",\"isCorrect\":false}]}]}");

        var question = questions.Single();
        Assert.Equal(QuestionType.Essay, question.QuestionType); // would have failed exam validation as Ordering
        Assert.Empty(question.Options);
        Assert.Contains("1. Only one", question.QuestionText);
    }

    public void Dispose() => _db.Dispose();
}
