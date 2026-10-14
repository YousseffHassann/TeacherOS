using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Messaging;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public sealed class RecordingChatNotifier : IChatRealtimeNotifier
{
    public List<(Guid TenantId, Guid ParticipantUserId, ChatMessageDto Message)> Pushed { get; } = [];

    public Task MessageSentAsync(Guid tenantId, Guid participantUserId, ChatMessageDto message, CancellationToken ct = default)
    {
        Pushed.Add((tenantId, participantUserId, message));
        return Task.CompletedTask;
    }
}

public sealed class RecordingChatPushNotifier : IChatPushNotifier
{
    public List<(Guid TenantId, IReadOnlyCollection<Guid> Recipients, ChatMessageDto Message)> Pushed { get; } = [];

    public Task MessageSentAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientUserIds, ChatMessageDto message, CancellationToken ct = default)
    {
        Pushed.Add((tenantId, recipientUserIds, message));
        return Task.CompletedTask;
    }
}

public class ChatServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly RecordingChatNotifier _notifier = new();
    private readonly RecordingChatPushNotifier _pushNotifier = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly User _teacherUser;
    private readonly User _studentUser;
    private readonly User _parentUser;
    private readonly Student _student;
    private readonly Parent _parent;
    private readonly ChatService _teacherService;
    private readonly ChatService _studentService;
    private readonly ChatService _parentService;

    public ChatServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        _teacherUser = new User { TenantId = _tenantId, FirstName = "Mona", LastName = "Teacher", Email = "t@x.local", PasswordHash = "x" };
        _studentUser = new User { TenantId = _tenantId, FirstName = "Ali", LastName = "Ahmed", FirstNameAr = "علي", LastNameAr = "أحمد", Email = "s@x.local", PasswordHash = "x" };
        _parentUser = new User { TenantId = _tenantId, FirstName = "Hassan", LastName = "Ahmed", Email = "p@x.local", PasswordHash = "x" };
        _student = new Student { TenantId = _tenantId, UserId = _studentUser.Id, FirstName = "Ali", LastName = "Ahmed", FirstNameAr = "علي", LastNameAr = "أحمد", EnrollmentDateUtc = _clock.UtcNow };
        _parent = new Parent { TenantId = _tenantId, UserId = _parentUser.Id, FirstName = "Hassan", LastName = "Ahmed" };
        _db.Context.AddRange(_teacherUser, _studentUser, _parentUser, _student, _parent);
        _db.Context.SaveChanges();

        _teacherService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _teacherUser.Id, Roles = [RoleNames.Teacher] });
        _studentService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _studentUser.Id, Roles = [RoleNames.Student] });
        _parentService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _parentUser.Id, Roles = [RoleNames.Parent] });
    }

    private ChatService Create(FakeCurrentUser user) => new(
        _db.Repo<Conversation>(), _db.Repo<ChatMessage>(), _db.Repo<Student>(), _db.Repo<Parent>(),
        _db.Repo<User>(), _db.Repo<UserRole>(), _db.UnitOfWork, user, _clock, _notifier, _pushNotifier,
        new SendMessageRequestValidator());

    /// <summary>Gives <paramref name="user"/> a role, creating the role row on first use.</summary>
    private void Grant(User user, string roleName)
    {
        var role = _db.Context.Roles.Local.FirstOrDefault(r => r.Name == roleName) ?? new Role { Name = roleName };
        _db.Context.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, Role = role });
        _db.Context.SaveChanges();
    }

    private User AddUser(Guid tenantId, string firstName, bool isActive = true)
    {
        var user = new User
        {
            TenantId = tenantId, FirstName = firstName, LastName = "Staff",
            Email = $"{Guid.NewGuid():N}@x.local", PasswordHash = "x", IsActive = isActive
        };
        _db.Context.Add(user);
        _db.Context.SaveChanges();
        return user;
    }

    [Fact]
    public async Task StartConversation_WithStudent_IsIdempotent()
    {
        var first = await _teacherService.StartConversationAsync(new StartConversationRequest(_student.Id, null));
        var second = await _teacherService.StartConversationAsync(new StartConversationRequest(_student.Id, null));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(ConversationParticipantType.Student, first.ParticipantType);
        Assert.Equal("Ali Ahmed", first.ParticipantName);
        Assert.Equal("علي أحمد", first.ParticipantNameAr);
    }

    [Fact]
    public async Task StartConversation_StudentWithoutPortalAccount_Conflicts()
    {
        var offline = new Student { TenantId = _tenantId, FirstName = "No", LastName = "Portal", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Add(offline);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _teacherService.StartConversationAsync(new StartConversationRequest(offline.Id, null)));
    }

    [Fact]
    public async Task StartConversation_BothOrNeitherTarget_Conflicts()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _teacherService.StartConversationAsync(new StartConversationRequest(null, null)));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _teacherService.StartConversationAsync(new StartConversationRequest(_student.Id, _parent.Id)));
    }

    [Fact]
    public async Task StudentAndTeacher_ShareOneThread()
    {
        var mine = await _studentService.GetMyConversationAsync();
        var teachers = await _teacherService.StartConversationAsync(new StartConversationRequest(_student.Id, null));

        Assert.Equal(mine.Id, teachers.Id);
    }

    [Fact]
    public async Task ParentConversation_ResolvesParentProfile()
    {
        var mine = await _parentService.GetMyConversationAsync();

        Assert.Equal(ConversationParticipantType.Parent, mine.ParticipantType);
        Assert.Equal(_parent.Id, mine.ParentId);
        Assert.Null(mine.StudentId);
    }

    [Fact]
    public async Task SendMessage_UpdatesPreview_CountsUnread_AndPushes()
    {
        var conversation = await _studentService.GetMyConversationAsync();
        await _studentService.SendMessageAsync(conversation.Id, new SendMessageRequest("Hello teacher!"));

        Assert.Equal(1, await _teacherService.GetUnreadCountAsync());
        Assert.Equal(0, await _studentService.GetUnreadCountAsync());

        var inbox = await _teacherService.GetConversationsAsync(1, 20);
        var item = Assert.Single(inbox.Items);
        Assert.Equal("Hello teacher!", item.LastMessagePreview);
        Assert.Equal(1, item.UnreadCount);

        var push = Assert.Single(_notifier.Pushed);
        Assert.Equal(_tenantId, push.TenantId);
        Assert.Equal(_studentUser.Id, push.ParticipantUserId);
        Assert.False(push.Message.SentByStaff);
    }

    [Fact]
    public async Task SendMessage_FromThePortal_AlertsEveryActiveTeacherAndAdminOfTheCenter()
    {
        Grant(_teacherUser, RoleNames.Teacher);
        var admin = AddUser(_tenantId, "Admin");
        Grant(admin, RoleNames.CenterAdmin);
        var assistant = AddUser(_tenantId, "Assistant");
        Grant(assistant, RoleNames.Teacher);
        Grant(assistant, RoleNames.Assistant);
        var leftTheCenter = AddUser(_tenantId, "Former", isActive: false);
        Grant(leftTheCenter, RoleNames.Teacher);
        var otherCenter = AddUser(Guid.NewGuid(), "Elsewhere");
        Grant(otherCenter, RoleNames.Teacher);
        Grant(_studentUser, RoleNames.Student);

        var conversation = await _studentService.GetMyConversationAsync();
        await _studentService.SendMessageAsync(conversation.Id, new SendMessageRequest("Is there class today?"));

        var push = Assert.Single(_pushNotifier.Pushed);
        Assert.Equal(_tenantId, push.TenantId);
        Assert.Equal(new[] { _teacherUser.Id, admin.Id, assistant.Id }.Order(), push.Recipients.Order());
        Assert.Equal("Is there class today?", push.Message.Body);
    }

    [Fact]
    public async Task SendMessage_StaffReply_AlertsOnlyTheParticipant()
    {
        Grant(_teacherUser, RoleNames.Teacher);
        var colleague = AddUser(_tenantId, "Colleague");
        Grant(colleague, RoleNames.Teacher);

        var conversation = await _teacherService.StartConversationAsync(new StartConversationRequest(_student.Id, null));
        await _teacherService.SendMessageAsync(conversation.Id, new SendMessageRequest("Yes, at 5."));

        var push = Assert.Single(_pushNotifier.Pushed);
        Assert.Equal([_studentUser.Id], push.Recipients);
        Assert.True(push.Message.SentByStaff);
    }

    [Fact]
    public async Task MarkRead_ClearsOwnSideOnly()
    {
        var conversation = await _studentService.GetMyConversationAsync();
        await _studentService.SendMessageAsync(conversation.Id, new SendMessageRequest("ping"));
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await _teacherService.SendMessageAsync(conversation.Id, new SendMessageRequest("pong"));

        // Replying already marked the staff side read; the student still has the reply pending.
        Assert.Equal(0, await _teacherService.GetUnreadCountAsync());
        Assert.Equal(1, await _studentService.GetUnreadCountAsync());

        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await _studentService.MarkReadAsync(conversation.Id);
        Assert.Equal(0, await _studentService.GetUnreadCountAsync());
    }

    [Fact]
    public async Task GetMessages_ReturnsAscending_AndPagesBackwards()
    {
        var conversation = await _studentService.GetMyConversationAsync();
        for (var i = 1; i <= 5; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await _studentService.SendMessageAsync(conversation.Id, new SendMessageRequest($"m{i}"));
        }

        var latest = await _teacherService.GetMessagesAsync(conversation.Id, null, 2);
        Assert.Equal(["m4", "m5"], latest.Select(m => m.Body));

        var older = await _teacherService.GetMessagesAsync(conversation.Id, latest[0].SentAtUtc, 2);
        Assert.Equal(["m2", "m3"], older.Select(m => m.Body));
    }

    [Fact]
    public async Task PortalUser_CannotTouchAnotherUsersThread()
    {
        var conversation = await _studentService.GetMyConversationAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => _parentService.GetMessagesAsync(conversation.Id, null, 50));
        await Assert.ThrowsAsync<NotFoundException>(() => _parentService.SendMessageAsync(conversation.Id, new SendMessageRequest("hi")));
    }

    [Fact]
    public async Task SendMessage_EmptyBody_FailsValidation()
    {
        var conversation = await _studentService.GetMyConversationAsync();
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _studentService.SendMessageAsync(conversation.Id, new SendMessageRequest("   ")));
    }

    public void Dispose() => _db.Dispose();
}
