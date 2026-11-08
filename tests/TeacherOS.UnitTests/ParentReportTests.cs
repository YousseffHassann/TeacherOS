using Microsoft.Extensions.Options;
using TeacherOS.Application.Common;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using Xunit;

namespace TeacherOS.UnitTests;

public class ParentReportComposerTests
{
    private static readonly DateTime Now = new(2026, 11, 6, 14, 0, 0, DateTimeKind.Utc);

    private static TopicMasteryDto T(string name, decimal score, MasteryLevel level, decimal? trend = null, int daysAgo = 2) =>
        new(Guid.NewGuid(), name, score, level, 4, trend, Now.AddDays(-daysAgo));

    private static ParentReportInput Input(IReadOnlyList<TopicMasteryDto> topics, int rounds = 0, int correct = 0, int questions = 0) =>
        new("Ali Ahmed", "علي أحمد", "Demo Academy", "أكاديمية التجربة", topics, rounds, correct, questions, Now);

    [Fact]
    public void English_report_lists_strengths_improvements_needs_and_practice()
    {
        var report = ParentReportComposer.Compose(Input([
            T("Fractions", 100, MasteryLevel.Mastered), T("Geometry", 90, MasteryLevel.Mastered), T("Algebra", 80, MasteryLevel.Solid),
            T("Ratios", 65, MasteryLevel.Shaky, trend: 25), T("Equations", 40, MasteryLevel.Weak, trend: 2)],
            rounds: 2, correct: 9, questions: 14), arabic: false);

        Assert.Equal("📊 Weekly progress: Ali Ahmed", report.Title);
        Assert.Equal(
            "💪 Strong: Fractions 100%, Geometry 90%\n" +
            "📈 Improved this week: Ratios 40% → 65%\n" +
            "🎯 Needs practice: Equations 40%, Ratios 65%\n" +
            "🔁 Rematch practice: 2 rounds, 9/14 right\n" +
            "\n" +
            "💡 Keep it up: a few more Rematch rounds will lock in Equations.\n" +
            "\n" +
            "— Demo Academy",
            report.Message);
    }

    [Fact]
    public void Arabic_report_uses_the_arabic_names_and_suggests_rematch_when_none_was_done()
    {
        var report = ParentReportComposer.Compose(Input([T("النسبة", 30, MasteryLevel.Weak)]), arabic: true);

        Assert.Equal("📊 التقرير الأسبوعي: علي أحمد", report.Title);
        Assert.Contains("🎯 يحتاج تدريبًا: النسبة 30%", report.Message);
        Assert.Contains("💡 نصيحة: جولة مراجعة مدتها 10 دقائق في بوابة الطالب تركّز على النسبة.", report.Message);
        Assert.EndsWith("— أكاديمية التجربة", report.Message);
        Assert.DoesNotContain("🔁", report.Message);
    }

    [Fact]
    public void No_weak_topics_reads_as_praise()
    {
        var report = ParentReportComposer.Compose(Input([T("Fractions", 95, MasteryLevel.Mastered)]), arabic: false);
        Assert.Contains("✅ No weak topics right now. Great work!", report.Message);
        Assert.DoesNotContain("💡", report.Message);
    }

    [Fact]
    public void Only_a_week_with_new_results_or_practice_has_news()
    {
        Assert.True(ParentReportComposer.HasNews(Input([T("Ratios", 50, MasteryLevel.Shaky, daysAgo: 3)])));
        Assert.False(ParentReportComposer.HasNews(Input([T("Ratios", 50, MasteryLevel.Shaky, daysAgo: 12)])));
        Assert.True(ParentReportComposer.HasNews(Input([T("Ratios", 50, MasteryLevel.Shaky, daysAgo: 12)], rounds: 1, correct: 1, questions: 2)));
        Assert.False(ParentReportComposer.HasNews(Input([])));
    }
}

public class ParentReportServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new() { UtcNow = new DateTime(2026, 11, 6, 14, 0, 0, DateTimeKind.Utc) };
    private readonly FakeNotificationService _notifications = new();
    private readonly FakeWhatsAppSender _whatsApp = new() { IsConfigured = false };
    private readonly Tenant _tenant;
    private readonly Course _course;
    private readonly Group _group;
    private readonly Student _ali;    // results this week, a parent with a phone
    private readonly Student _mona;   // results only weeks ago
    private readonly Student _omar;   // results this week, no parent
    private readonly Topic _ratios;
    private readonly FakeCurrentUser _teacher;

    public ParentReportServiceTests()
    {
        _tenant = new Tenant { Name = "Demo Academy", NameAr = "أكاديمية التجربة", Slug = "demo", ParentReportLanguage = "en" };
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenant.Id });
        var math = new Subject { TenantId = _tenant.Id, Name = "Math" };
        _course = new Course { TenantId = _tenant.Id, SubjectId = math.Id, Title = "Grade 7 Math" };
        _group = new Group { TenantId = _tenant.Id, CourseId = _course.Id, Name = "Saturday" };
        _ali = NewStudent("Ali", "علي");
        _mona = NewStudent("Mona", "منى");
        _omar = NewStudent("Omar", "عمر");
        _ratios = new Topic { TenantId = _tenant.Id, SubjectId = math.Id, Name = "Ratios" };
        var aliParent = new Parent { TenantId = _tenant.Id, FirstName = "Hoda", LastName = "Ahmed", PhoneNumber = "01001234567" };
        var monaParent = new Parent { TenantId = _tenant.Id, FirstName = "Sara", LastName = "Said", UserId = Guid.NewGuid() };
        _db.Context.AddRange(_tenant, math, _course, _group, _ali, _mona, _omar, _ratios, aliParent, monaParent);
        _db.Context.StudentParents.AddRange(
            new StudentParent { TenantId = _tenant.Id, StudentId = _ali.Id, ParentId = aliParent.Id },
            new StudentParent { TenantId = _tenant.Id, StudentId = _mona.Id, ParentId = monaParent.Id });
        foreach (var s in new[] { _ali, _mona, _omar })
            _db.Context.GroupStudents.Add(new GroupStudent { GroupId = _group.Id, StudentId = s.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        GiveResult(_ali, daysAgo: 2, earned: 0.5m);
        GiveResult(_mona, daysAgo: 20, earned: 1);
        GiveResult(_omar, daysAgo: 1, earned: 0);
        _teacher = new FakeCurrentUser { TenantId = _tenant.Id, UserId = Guid.NewGuid(), Roles = [RoleNames.Teacher] };
    }

    public void Dispose() => _db.Dispose();

    private Student NewStudent(string first, string firstAr) => new()
    {
        TenantId = _tenant.Id, UserId = Guid.NewGuid(), FirstName = first, LastName = "Test",
        FirstNameAr = firstAr, LastNameAr = "تجربة", EnrollmentDateUtc = _clock.UtcNow
    };

    private void GiveResult(Student student, int daysAgo, decimal earned)
    {
        var exam = new Exam { TenantId = _tenant.Id, CourseId = _course.Id, Title = "Quiz" };
        var question = new ExamQuestion
        {
            ExamId = exam.Id, QuestionType = QuestionType.ShortAnswer, QuestionText = "q", Points = 1, TopicId = _ratios.Id
        };
        exam.Questions.Add(question);
        var at = _clock.UtcNow.AddDays(-daysAgo);
        var attempt = new ExamAttempt
        {
            TenantId = _tenant.Id, ExamId = exam.Id, StudentId = student.Id, StartedAtUtc = at, SubmittedAtUtc = at,
            Status = AttemptStatus.Graded
        };
        attempt.Answers.Add(new ExamAnswer { ExamAttemptId = attempt.Id, ExamQuestionId = question.Id, AwardedPoints = earned });
        _db.Context.AddRange(exam, attempt);
        _db.Context.SaveChanges();
    }

    private ParentReportService Service() => new(
        new MasteryService(_db.Repo<ExamAttempt>(), _db.Repo<Assignment>(), _db.Repo<ArenaPlayer>(), _db.Repo<RematchSet>(),
            _db.Repo<Topic>(), _db.Repo<Student>(), _db.Repo<Group>(), _db.Repo<GroupStudent>(), _clock),
        _notifications,
        new WhatsAppContactsBuilder(_db.Repo<Student>(), _db.Repo<StudentParent>(), _db.Repo<Parent>(), _db.Repo<Tenant>(), Options.Create(new AppOptions())),
        new FakeWhatsAppSenderResolver(_whatsApp),
        _db.Repo<ParentReport>(), _db.Repo<RematchSet>(), _db.Repo<Student>(), _db.Repo<StudentParent>(), _db.Repo<Parent>(),
        _db.Repo<Group>(), _db.Repo<GroupStudent>(), _db.Repo<Tenant>(), _db.UnitOfWork, _teacher, _clock);

    [Fact]
    public async Task Preview_marks_who_gets_a_report_and_why_others_do_not()
    {
        var preview = await Service().PreviewGroupAsync(_group.Id);

        Assert.Equal(("en", false), (preview.Settings.Language, preview.Settings.WeeklyEnabled));
        var byName = preview.Students.ToDictionary(s => s.StudentName);
        Assert.Equal(ParentReportStatus.Ready, byName["Ali Test"].Status);
        Assert.Equal(ParentReportStatus.NothingNew, byName["Mona Test"].Status);
        Assert.Equal(ParentReportStatus.NoParents, byName["Omar Test"].Status);
        Assert.Equal("📊 Weekly progress: Ali Test", byName["Ali Test"].Title);
        Assert.Contains("🎯 Needs practice: Ratios 50%", byName["Ali Test"].Message);
    }

    [Fact]
    public async Task Sending_reaches_the_ready_families_once_a_week_and_offers_tap_to_send_without_a_gateway()
    {
        _notifications.ProgressReportReach = 1;
        var result = await Service().SendGroupAsync(_group.Id, new SendParentReportsRequest(null));

        Assert.Equal((1, 1, 2), (result.SentCount, result.RecipientCount, result.SkippedCount));
        var sent = Assert.Single(_notifications.ProgressReports);
        Assert.Equal(_ali.Id, sent.StudentId);
        var record = Assert.Single(_db.Context.ParentReports);
        Assert.Equal((ParentReportTrigger.Manual, "en", _teacher.UserId), (record.Trigger, record.Language, record.SentByUserId));
        // No WhatsApp gateway: the teacher gets a prefilled link for Ali's mother.
        var contact = Assert.Single(result.WhatsAppContacts);
        Assert.Equal("Hoda Ahmed", contact.Name);
        Assert.Contains("wa.me/201001234567", contact.Link);

        // A second click the same week sends nothing new.
        var again = await Service().SendGroupAsync(_group.Id, new SendParentReportsRequest(null));
        Assert.Equal(0, again.SentCount);
        Assert.Single(_notifications.ProgressReports);
        Assert.Equal(ParentReportStatus.AlreadySent,
            (await Service().PreviewGroupAsync(_group.Id)).Students.Single(s => s.StudentId == _ali.Id).Status);

        // Next week (with new results) it goes out again.
        _clock.UtcNow = _clock.UtcNow.AddDays(7);
        GiveResult(_ali, daysAgo: 1, earned: 1);
        Assert.Equal(1, (await Service().SendGroupAsync(_group.Id, new SendParentReportsRequest(null))).SentCount);
    }

    [Fact]
    public async Task With_a_gateway_the_reports_go_out_automatically_and_no_links_are_offered()
    {
        _whatsApp.IsConfigured = true;
        var result = await Service().SendGroupAsync(_group.Id, new SendParentReportsRequest([_ali.Id]));
        Assert.Equal(1, result.SentCount);
        Assert.Empty(result.WhatsAppContacts);
    }

    [Fact]
    public async Task The_friday_job_sends_only_when_the_center_turned_it_on_in_its_language()
    {
        Assert.Equal(0, await Service().RunScheduledAsync());
        Assert.Empty(_notifications.ProgressReports);

        await Service().UpdateSettingsAsync(new ParentReportSettingsDto(true, "ar"));
        Assert.Equal(1, await Service().RunScheduledAsync());

        var sent = Assert.Single(_notifications.ProgressReports);
        Assert.Equal("📊 التقرير الأسبوعي: علي تجربة", sent.Title);
        Assert.Equal(ParentReportTrigger.Scheduled, Assert.Single(_db.Context.ParentReports).Trigger);

        await Assert.ThrowsAsync<ConflictException>(() => Service().UpdateSettingsAsync(new ParentReportSettingsDto(true, "fr")));
    }
}

/// <summary>The real notification path: portal parents get the inbox item, phone-only parents WhatsApp.</summary>
public class ProgressReportNotificationTests : IDisposable
{
    private readonly TestDb _db;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly IOptions<AppOptions> _options = Options.Create(new AppOptions { DefaultPhoneCountryCode = "20" });
    private readonly Student _ali;
    private readonly Parent _portalParent;

    public ProgressReportNotificationTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        var tenant = new Tenant
        {
            Id = _tenantId, Name = "Center", Slug = "center", WhatsAppIdInstance = "instance-1", WhatsAppApiToken = "token-1"
        };
        _ali = new Student { TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Ali", LastName = "Test", EnrollmentDateUtc = DateTime.UtcNow };
        _portalParent = new Parent { TenantId = _tenantId, FirstName = "Sara", LastName = "Test", UserId = Guid.NewGuid() };
        var phoneOnly = new Parent { TenantId = _tenantId, FirstName = "Hoda", LastName = "Test", PhoneNumber = "01001234567" };
        _db.Context.AddRange(tenant, _ali, _portalParent, phoneOnly,
            new StudentParent { TenantId = _tenantId, StudentId = _ali.Id, ParentId = _portalParent.Id },
            new StudentParent { TenantId = _tenantId, StudentId = _ali.Id, ParentId = phoneOnly.Id });
        _db.Context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Reaches_portal_parents_in_the_inbox_and_phone_only_parents_on_whatsapp_but_not_the_student()
    {
        var dispatcher = new FakeNotificationDispatcher();
        var user = new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher] };
        var service = new NotificationService(
            _db.Repo<Notification>(), _db.Repo<NotificationRecipient>(), _db.Repo<Student>(),
            _db.Repo<StudentParent>(), _db.Repo<Parent>(), _db.Repo<GroupStudent>(),
            _db.Repo<Assignment>(), _db.Repo<AssignmentSubmission>(), _db.Repo<Tenant>(),
            new FakeWhatsAppSenderResolver(new FakeWhatsAppSender()), _options, new FakePaymentGate(),
            dispatcher, _db.UnitOfWork, user, new FakeClock(),
            new WhatsAppContactsBuilder(_db.Repo<Student>(), _db.Repo<StudentParent>(), _db.Repo<Parent>(), _db.Repo<Tenant>(), _options),
            new AnnouncementRequestValidator());

        var reached = await service.SendProgressReportAsync(_ali.Id, "📊 Weekly progress: Ali Test", "💪 Strong: Ratios 90%");

        Assert.Equal(2, reached);
        var (notification, userIds) = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(TeacherOS.Domain.Notifications.NotificationType.ProgressReport, notification.Type);
        Assert.Equal([_portalParent.UserId!.Value], userIds);
    }
}
