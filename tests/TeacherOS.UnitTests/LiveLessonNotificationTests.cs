using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Notifications;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>The "live now" alert as it leaves on each channel: a chat gets the lesson's link.</summary>
public class LiveLessonNotificationTests : IDisposable
{
    private const long AliChatId = 777;

    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _user;
    private readonly IOptions<AppOptions> _options =
        Options.Create(new AppOptions { PublicWebUrl = "https://app.test/", DefaultPhoneCountryCode = "20" });
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _lessonId = Guid.NewGuid();
    private readonly Student _ali;

    private string LessonLink => $"https://app.test/portal/lessons/{_lessonId}";

    public LiveLessonNotificationTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = Guid.NewGuid(), Roles = [RoleNames.Teacher] };

        var tenant = new Tenant
        {
            Id = _tenantId, Name = "Center", Slug = "center",
            WhatsAppIdInstance = "instance-1", WhatsAppApiToken = "token-1"
        };
        var aliUser = new User
        {
            TenantId = _tenantId, FirstName = "Ali", LastName = "Test", Email = "ali@x.local",
            PasswordHash = "x", TelegramChatId = AliChatId
        };
        _ali = new Student
        {
            TenantId = _tenantId, UserId = aliUser.Id, FirstName = "Ali", LastName = "Test",
            PhoneNumber = "01012345678", EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.AddRange(tenant, aliUser, _ali);
        _db.Context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private NotificationService ServiceWith(INotificationDispatcher dispatcher) => new(
        _db.Repo<Notification>(), _db.Repo<NotificationRecipient>(), _db.Repo<Student>(),
        _db.Repo<StudentParent>(), _db.Repo<Parent>(), _db.Repo<GroupStudent>(),
        _db.Repo<Assignment>(), _db.Repo<AssignmentSubmission>(), _db.Repo<Tenant>(),
        new FakeWhatsAppSenderResolver(new FakeWhatsAppSender()), _options, new FakePaymentGate(),
        dispatcher, _db.UnitOfWork, _user, _clock,
        new WhatsAppContactsBuilder(_db.Repo<Student>(), _db.Repo<StudentParent>(), _db.Repo<Parent>(), _db.Repo<Tenant>(), _options),
        new AnnouncementRequestValidator());

    [Fact]
    public async Task OnTelegram_TheAlertCarriesTheLessonsLink()
    {
        var telegram = new FakeTelegramSender { IsConfigured = true };
        var service = ServiceWith(new TelegramNotificationDispatcher(
            _db.Repo<User>(), _db.Repo<Tenant>(), telegram, _options, NullLogger<TelegramNotificationDispatcher>.Instance));

        await service.NotifyLiveLessonStartedAsync(_lessonId, "Waves", [_ali.Id]);

        var message = Assert.Single(telegram.Sent);
        Assert.Equal(AliChatId, message.ChatId);
        Assert.Contains("Waves", message.Text);
        Assert.EndsWith("\n\n" + LessonLink, message.Text);
    }

    [Fact]
    public async Task OnWhatsApp_TheAlertCarriesTheLessonsLink()
    {
        var whatsApp = new AwaitableWhatsAppSender();
        var service = ServiceWith(new WhatsAppNotificationDispatcher(
            _db.Repo<User>(), _db.Repo<Student>(), _db.Repo<Parent>(), _db.Repo<Tenant>(),
            new FakeWhatsAppSenderResolver(whatsApp), _options, NullLogger<WhatsAppNotificationDispatcher>.Instance));

        await service.NotifyLiveLessonStartedAsync(_lessonId, "Waves", [_ali.Id]);

        // Delivery is detached from the caller; the first message leaves at once.
        var message = await whatsApp.FirstMessage.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("201012345678", message.Digits);
        Assert.Contains("Waves", message.Text);
        Assert.EndsWith("\n\n" + LessonLink, message.Text);
    }

    [Fact]
    public async Task InTheInbox_TheAlertNamesItsLesson_AndKeepsItsTextFreeOfLinks()
    {
        var dispatcher = new FakeNotificationDispatcher();

        await ServiceWith(dispatcher).NotifyLiveLessonStartedAsync(_lessonId, "Waves", [_ali.Id]);

        var stored = Assert.Single(_db.Context.Notifications);
        Assert.Equal(NotificationType.LiveLesson, stored.Type);
        Assert.Equal(_lessonId, stored.RelatedEntityId);
        Assert.DoesNotContain("http", stored.Message);
        Assert.Equal(new[] { _ali.UserId!.Value }, Assert.Single(dispatcher.Dispatched).UserIds);
    }

    [Fact]
    public void OtherNotifications_GoToChatsAsTextAlone()
    {
        var announcement = new Notification
        {
            TenantId = _tenantId, Type = NotificationType.Announcement, Title = "No class Friday",
            Message = "See you Sunday.", RelatedEntityId = Guid.NewGuid()
        };

        Assert.Equal("🏫 Muthabr | مثابر\n\n📢 No class Friday\n\nSee you Sunday.",
            NotificationChatText.Compose(announcement, _options.Value.PublicWebUrl, centerName: null));
    }

    /// <summary>Hands the first message to the test, since the dispatcher sends from a background task.</summary>
    private sealed class AwaitableWhatsAppSender : IWhatsAppSender
    {
        private readonly TaskCompletionSource<(string Digits, string Text)> _first =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(string Digits, string Text)> FirstMessage => _first.Task;
        public bool IsConfigured => true;

        public Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default)
        {
            _first.TrySetResult((phoneDigits, text));
            return Task.FromResult(true);
        }

        public Task<bool> SendAsync(string idInstance, string apiToken, string phoneDigits, string text, CancellationToken ct = default) =>
            SendAsync(phoneDigits, text, ct);

        public Task<WhatsAppInstanceState> GetInstanceStateAsync(string idInstance, string apiToken, CancellationToken ct = default) =>
            Task.FromResult(new WhatsAppInstanceState("authorized", null, null));
    }
}
