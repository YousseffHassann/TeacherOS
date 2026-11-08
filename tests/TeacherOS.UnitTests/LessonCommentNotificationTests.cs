using System.Globalization;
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

/// <summary>Lesson discussion alerts: worded for each recipient, pointing at the lesson, and kept
/// to the inbox and the device — never a WhatsApp, Telegram or email per comment.</summary>
public class LessonCommentNotificationTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeCurrentUser _user;
    private readonly IOptions<AppOptions> _options =
        Options.Create(new AppOptions { PublicWebUrl = "https://app.test/", DefaultPhoneCountryCode = "20" });
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _lessonId = Guid.NewGuid();
    private readonly User _mona;
    private readonly User _sami;
    private readonly FakeNotificationDispatcher _dispatcher = new();

    public LessonCommentNotificationTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _user = new FakeCurrentUser { TenantId = _tenantId, UserId = Guid.NewGuid(), Roles = [RoleNames.Student] };

        var tenant = new Tenant
        {
            Id = _tenantId, Name = "Center", Slug = "center",
            WhatsAppIdInstance = "instance-1", WhatsAppApiToken = "token-1"
        };
        _mona = new User
        {
            TenantId = _tenantId, FirstName = "Mona", LastName = "Teacher", Email = "mona@x.local",
            PasswordHash = "x", TelegramChatId = 101, PhoneNumber = "01011111111"
        };
        _sami = new User
        {
            TenantId = _tenantId, FirstName = "Sami", LastName = "Admin", Email = "sami@x.local",
            PasswordHash = "x", TelegramChatId = 102, PhoneNumber = "01022222222"
        };
        _db.Context.AddRange(tenant, _mona, _sami);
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
    public async Task AReply_TellsItsAuthorApartFromTheStaff_BothPointingAtTheLesson()
    {
        // Mona is both the replied-to author and staff: she hears it once, as a reply.
        await ServiceWith(_dispatcher).NotifyLessonCommentAsync(
            _lessonId, "Fractions", "Ali Ahmed", "Thanks!", _mona.Id, [_mona.Id, _sami.Id]);

        Assert.Equal(2, _dispatcher.Dispatched.Count);
        var (reply, replyTo) = _dispatcher.Dispatched[0];
        Assert.Equal(new[] { _mona.Id }, replyTo);
        Assert.Equal("💬 New reply", reply.Title);
        Assert.Equal("Ali Ahmed replied to your comment on \"Fractions\": Thanks!", reply.Message);
        var (comment, staff) = _dispatcher.Dispatched[1];
        Assert.Equal(new[] { _sami.Id }, staff);
        Assert.Equal("Ali Ahmed commented on \"Fractions\": Thanks!", comment.Message);

        Assert.All(_db.Context.Notifications, n =>
        {
            Assert.Equal(NotificationType.LessonComment, n.Type);
            Assert.Equal(_lessonId, n.RelatedEntityId);
        });
    }

    [Fact]
    public async Task AReaction_SaysWhoReactedWithWhat_ToTheCommentsAuthor()
    {
        await ServiceWith(_dispatcher).NotifyLessonCommentReactionAsync(
            _lessonId, "Fractions", "Ali Ahmed", "❤️", "Great work everyone", _mona.Id);

        var (notification, userIds) = Assert.Single(_dispatcher.Dispatched);
        Assert.Equal(new[] { _mona.Id }, userIds);
        Assert.Equal(NotificationType.LessonCommentReaction, notification.Type);
        Assert.Equal(_lessonId, notification.RelatedEntityId);
        Assert.Equal("❤️ New reaction", notification.Title);
        Assert.Equal("Ali Ahmed reacted ❤️ to your comment on \"Fractions\": Great work everyone", notification.Message);
    }

    [Fact]
    public async Task InArabic_TheReactionReadsInArabic()
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar-EG");
        try
        {
            await ServiceWith(_dispatcher).NotifyLessonCommentReactionAsync(
                _lessonId, "الكسور", "علي أحمد", "👍", "شرح ممتاز", _mona.Id);
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }

        var notification = Assert.Single(_dispatcher.Dispatched).Notification;
        Assert.Equal("👍 تفاعل جديد", notification.Title);
        Assert.Equal("تفاعل علي أحمد بـ 👍 مع تعليقك في درس \"الكسور\": شرح ممتاز", notification.Message);
    }

    [Fact]
    public async Task ALongComment_IsQuotedOnOneLine_AndCut()
    {
        var body = "First line\n\nsecond line " + new string('x', 400);

        await ServiceWith(_dispatcher).NotifyLessonCommentAsync(
            _lessonId, "Fractions", "Ali Ahmed", body, repliedToUserId: null, [_sami.Id]);

        var message = Assert.Single(_dispatcher.Dispatched).Notification.Message;
        Assert.Contains(": First line second line xxx", message);
        Assert.DoesNotContain('\n', message);
        Assert.EndsWith("…", message);
        Assert.True(message.Length < 200);
    }

    [Fact]
    public async Task DiscussionAlerts_StayOffChatsAndEmail_WhileOtherAlertsStillReachThem()
    {
        var telegram = new FakeTelegramSender { IsConfigured = true };
        var whatsApp = new FakeWhatsAppSenderResolver(new FakeWhatsAppSender());
        var everyChannel = new CompositeNotificationDispatcher(
            new SmtpNotificationDispatcher(_db.Repo<User>(), Options.Create(new SmtpOptions()),
                NullLogger<SmtpNotificationDispatcher>.Instance),
            new TelegramNotificationDispatcher(_db.Repo<User>(), _db.Repo<Tenant>(), telegram, _options,
                NullLogger<TelegramNotificationDispatcher>.Instance),
            new WhatsAppNotificationDispatcher(_db.Repo<User>(), _db.Repo<Student>(), _db.Repo<Parent>(), _db.Repo<Tenant>(),
                whatsApp, _options, NullLogger<WhatsAppNotificationDispatcher>.Instance),
            new WebPushNotificationDispatcher(new BackgroundWebPush(
                new FakeWebPushSender { IsConfigured = false }, null!, NullLogger<BackgroundWebPush>.Instance)));
        var service = ServiceWith(everyChannel);

        await service.NotifyLessonCommentAsync(_lessonId, "Fractions", "Ali Ahmed", "Hi", _mona.Id, [_sami.Id]);
        await service.NotifyLessonCommentReactionAsync(_lessonId, "Fractions", "Ali Ahmed", "👍", "Hi", _mona.Id);

        Assert.Empty(telegram.Sent);
        Assert.Empty(whatsApp.ResolvedGateways); // the WhatsApp leg never even looked up a route
        Assert.Equal(3, _db.Context.NotificationRecipients.Count()); // the inbox has every one

        await everyChannel.DispatchAsync(
            new Notification { TenantId = _tenantId, Type = NotificationType.Announcement, Title = "t", Message = "m" },
            [_mona.Id]);
        Assert.Single(telegram.Sent);
        Assert.Single(whatsApp.ResolvedGateways);
    }
}
