using Microsoft.Extensions.Logging.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Only the paid-through lookup is exercised by the comment service.</summary>
public sealed class FakePaymentGate : IPaymentService
{
    public DateTime? PaidThroughUtc { get; set; }

    public Task<DateTime?> GetPaidThroughUtcAsync(Guid studentId, CancellationToken ct = default) =>
        Task.FromResult(PaidThroughUtc);

    public Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<PlanDto> CreatePlanAsync(CreatePlanRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task SubscribeAsync(Guid studentId, SubscribeRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<BulkSubscribeResultDto> SubscribeAllAsync(Guid planId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<BulkSubscribeResultDto> SubscribeBulkAsync(Guid planId, BulkSubscribeRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task EndSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<PaymentTransactionDto> RecordAsync(RecordPaymentRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<BulkRecordResultDto> RecordBulkAsync(RecordBulkPaymentRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<PagedResult<PaymentTransactionDto>> GetTransactionsAsync(int page, int pageSize, Guid? studentId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<StudentPaymentStatusDto> GetStudentStatusAsync(Guid studentId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<StudentPaymentStatusDto>> GetOverdueAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<bool> IsPaymentCurrentAsync(Guid studentId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<bool> CanAttendSessionAsync(Guid studentId, Guid groupId, bool sessionAlreadyAttended, CancellationToken ct = default) => throw new NotSupportedException();
}

public class LessonCommentServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakePaymentGate _payments = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly User _teacherUser;
    private readonly User _adminUser;
    private readonly User _studentUser;
    private readonly User _outsiderUser;
    private readonly Student _student;
    private readonly Student _outsider;
    private readonly Lesson _lesson;
    private readonly LessonCommentService _teacherService;
    private readonly LessonCommentService _studentService;
    private readonly LessonCommentService _outsiderService;

    public LessonCommentServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Math" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Algebra" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _teacherUser = new User { TenantId = _tenantId, FirstName = "Mona", LastName = "Teacher", Email = "t@x.local", PasswordHash = "x" };
        _adminUser = new User { TenantId = _tenantId, FirstName = "Sami", LastName = "Admin", Email = "a@x.local", PasswordHash = "x" };
        var formerTeacher = new User { TenantId = _tenantId, FirstName = "Old", LastName = "Teacher", Email = "f@x.local", PasswordHash = "x", IsActive = false };
        _studentUser = new User { TenantId = _tenantId, FirstName = "Ali", LastName = "Ahmed", FirstNameAr = "علي", LastNameAr = "أحمد", Email = "s@x.local", PasswordHash = "x" };
        _outsiderUser = new User { TenantId = _tenantId, FirstName = "Omar", LastName = "Out", Email = "o@x.local", PasswordHash = "x" };
        _student = new Student { TenantId = _tenantId, UserId = _studentUser.Id, FirstName = "Ali", LastName = "Ahmed", EnrollmentDateUtc = _clock.UtcNow };
        _outsider = new Student { TenantId = _tenantId, UserId = _outsiderUser.Id, FirstName = "Omar", LastName = "Out", EnrollmentDateUtc = _clock.UtcNow };
        _lesson = new Lesson { TenantId = _tenantId, CourseId = course.Id, GroupId = group.Id, Title = "Fractions", IsPublished = true };

        var teacherRole = new Role { Name = RoleNames.Teacher };
        var adminRole = new Role { Name = RoleNames.CenterAdmin };
        var studentRole = new Role { Name = RoleNames.Student };
        _db.Context.AddRange(subject, course, group, _teacherUser, _adminUser, formerTeacher, _studentUser, _outsiderUser,
            _student, _outsider, _lesson, teacherRole, adminRole, studentRole,
            new UserRole { UserId = _teacherUser.Id, RoleId = teacherRole.Id },
            new UserRole { UserId = _adminUser.Id, RoleId = adminRole.Id },
            new UserRole { UserId = formerTeacher.Id, RoleId = teacherRole.Id },
            new UserRole { UserId = _studentUser.Id, RoleId = studentRole.Id });
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        _teacherService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _teacherUser.Id, Roles = [RoleNames.Teacher] });
        _studentService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _studentUser.Id, Roles = [RoleNames.Student] });
        _outsiderService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _outsiderUser.Id, Roles = [RoleNames.Student] });
    }

    private LessonCommentService Create(FakeCurrentUser user) => new(
        _db.Repo<Lesson>(), _db.Repo<LessonComment>(), _db.Repo<LessonCommentReaction>(),
        _db.Repo<Student>(), _db.Repo<GroupStudent>(), _db.Repo<User>(), _db.Repo<UserRole>(),
        _payments,
        new LessonGateService(_db.Repo<GroupStudent>(), _db.Repo<Lesson>(), _db.Repo<LessonResource>(),
            _db.Repo<LessonResourceWatch>(), _db.Repo<TeacherOS.Domain.Assessments.Exam>(), _db.Repo<TeacherOS.Domain.Assessments.ExamAttempt>(), _clock),
        _notifications, _db.UnitOfWork, user, _clock,
        new AddLessonCommentRequestValidator(), new SetReactionRequestValidator(),
        NullLogger<LessonCommentService>.Instance);

    [Fact]
    public async Task EnrolledStudent_CanComment_TeacherFlagged()
    {
        var student = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Great lesson!", null));
        var teacher = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Thanks!", student.Id));

        Assert.False(student.AuthorIsStaff);
        Assert.True(teacher.AuthorIsStaff);
        Assert.Equal(student.Id, teacher.ParentCommentId);

        var thread = await _studentService.GetForLessonAsync(_lesson.Id);
        Assert.Equal(2, thread.Comments.Count);
        Assert.False(thread.IsClosed);
        Assert.False(thread.CanClose);
    }

    [Fact]
    public async Task UnenrolledStudent_IsForbidden()
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _outsiderService.GetForLessonAsync(_lesson.Id));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _outsiderService.AddAsync(_lesson.Id, new AddLessonCommentRequest("hi", null)));
    }

    [Fact]
    public async Task UnpublishedLesson_HiddenFromStudents_OpenToStaff()
    {
        _lesson.IsPublished = false;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(() => _studentService.GetForLessonAsync(_lesson.Id));
        Assert.Empty((await _teacherService.GetForLessonAsync(_lesson.Id)).Comments);
    }

    [Fact]
    public async Task PaymentLapse_LocksNewerLessons()
    {
        _lesson.LessonDateUtc = _clock.UtcNow;
        _db.Context.SaveChanges();
        _payments.PaidThroughUtc = _clock.UtcNow.AddDays(-10);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("hi", null)));
    }

    [Fact]
    public async Task ReplyToReply_IsRejected()
    {
        var top = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("top", null));
        var reply = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("reply", top.Id));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("nested", reply.Id)));
    }

    [Fact]
    public async Task Delete_AuthorOrStaffOnly_TakesRepliesAlong()
    {
        var top = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("top", null));
        await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("reply", top.Id));
        var teacherComment = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("mine", null));

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _studentService.DeleteAsync(_lesson.Id, teacherComment.Id));

        await _studentService.DeleteAsync(_lesson.Id, top.Id); // own comment + teacher's reply under it
        var thread = await _teacherService.GetForLessonAsync(_lesson.Id);
        Assert.Equal([teacherComment.Id], thread.Comments.Select(c => c.Id));
    }

    [Fact]
    public async Task ClosedThread_RefusesStudents_StaffKeepPosting()
    {
        var question = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("question", null));

        var closed = await _teacherService.SetClosedAsync(_lesson.Id, new SetCommentsClosedRequest(true));
        Assert.True(closed.IsClosed);
        Assert.True(closed.CanClose);

        // Students still read the thread and see the lock, but cannot post or reply.
        var studentView = await _studentService.GetForLessonAsync(_lesson.Id);
        Assert.True(studentView.IsClosed);
        Assert.False(studentView.CanClose);
        Assert.Single(studentView.Comments);
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("late", null)));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("late reply", question.Id)));

        // The teacher can still answer the open question and leave a closing note.
        await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("answer", question.Id));
        await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("thread closed", null));

        // Reactions on existing comments are not part of the lock.
        var reacted = await _studentService.SetReactionAsync(_lesson.Id, question.Id, new SetReactionRequest("👍"));
        Assert.Single(reacted.Reactions);

        var reopened = await _teacherService.SetClosedAsync(_lesson.Id, new SetCommentsClosedRequest(false));
        Assert.False(reopened.IsClosed);
        Assert.Equal(3, reopened.Comments.Count);
        await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("back again", null));
    }

    [Fact]
    public async Task SetClosed_IsStaffOnly()
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _studentService.SetClosedAsync(_lesson.Id, new SetCommentsClosedRequest(true)));

        _db.Context.ChangeTracker.Clear();
        var lesson = await _db.Context.Lessons.FindAsync(_lesson.Id);
        Assert.False(lesson!.CommentsClosed);
    }

    [Fact]
    public async Task Reactions_ReplaceToggleAndSummarize()
    {
        var comment = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("react to me", null));

        await _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("👍"));
        var replaced = await _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("❤️"));
        var summary = Assert.Single(replaced.Reactions);
        Assert.Equal("❤️", summary.Emoji);
        Assert.Equal(1, summary.Count);
        Assert.True(summary.ReactedByMe);

        var teacherView = await _teacherService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("❤️"));
        summary = Assert.Single(teacherView.Reactions);
        Assert.Equal(2, summary.Count);

        var cleared = await _studentService.RemoveReactionAsync(_lesson.Id, comment.Id);
        summary = Assert.Single(cleared.Reactions);
        Assert.Equal(1, summary.Count);
        Assert.False(summary.ReactedByMe);
    }

    [Fact]
    public async Task Reaction_OutsidePalette_FailsValidation()
    {
        var comment = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("hm", null));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("🖕")));
    }

    [Fact]
    public async Task Reactions_SayWhoPickedWhichEmoji()
    {
        var comment = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("My answer", null));
        await _teacherService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("❤️"));
        await _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("👍"));

        var reactions = Assert.Single((await _studentService.GetForLessonAsync(_lesson.Id)).Comments).Reactions;

        var heart = Assert.Single(Assert.Single(reactions, r => r.Emoji == "❤️").ReactedBy);
        Assert.Equal(_teacherUser.Id, heart.UserId);
        Assert.Equal("Mona Teacher", heart.Name);
        Assert.Null(heart.NameAr);
        var like = Assert.Single(Assert.Single(reactions, r => r.Emoji == "👍").ReactedBy);
        Assert.Equal(_studentUser.Id, like.UserId);
        Assert.Equal("علي أحمد", like.NameAr);
    }

    [Fact]
    public async Task StudentComment_AlertsTheActiveStaff()
    {
        await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("What is a numerator?", null));

        var alert = Assert.Single(_notifications.CommentAlerts);
        Assert.Equal(_lesson.Id, alert.LessonId);
        Assert.Equal("Ali Ahmed", alert.AuthorName);
        Assert.Equal("What is a numerator?", alert.Body);
        Assert.Null(alert.RepliedToUserId);
        // Teachers and admins alike; a deactivated teacher is left out.
        Assert.Equal(new[] { _teacherUser.Id, _adminUser.Id }.Order(), alert.StaffUserIds.Order());
    }

    [Fact]
    public async Task Reply_AlertsTheRepliedToAuthor_AndTheStaffOnlyWhenAStudentPosted()
    {
        var question = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Question", null));
        var note = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Note", null));
        _notifications.CommentAlerts.Clear();

        await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Answer", question.Id));
        var answer = Assert.Single(_notifications.CommentAlerts);
        Assert.Equal(_studentUser.Id, answer.RepliedToUserId);
        Assert.Empty(answer.StaffUserIds);

        _notifications.CommentAlerts.Clear();
        await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Thanks", note.Id));
        var thanks = Assert.Single(_notifications.CommentAlerts);
        Assert.Equal(_teacherUser.Id, thanks.RepliedToUserId);
        Assert.Contains(_adminUser.Id, thanks.StaffUserIds);
    }

    [Fact]
    public async Task StaffNote_AndAReplyToOneself_AlertNobody()
    {
        var note = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Read chapter 3", null));
        await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("…and 4", note.Id));

        Assert.Empty(_notifications.CommentAlerts);
    }

    [Fact]
    public async Task FirstReaction_AlertsTheAuthor_SwitchingEmojiOrReactingToOneselfDoesNot()
    {
        var comment = await _teacherService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Well done all", null));

        await _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("👍"));
        await _studentService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("❤️"));
        await _teacherService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("🎉"));

        Assert.Equal((_lesson.Id, "Ali Ahmed", "👍", _teacherUser.Id), Assert.Single(_notifications.ReactionAlerts));
    }

    [Fact]
    public async Task ABrokenAlertChannel_NeverFailsTheCommentOrTheReaction()
    {
        _notifications.FailCommentAlerts = true;

        var comment = await _studentService.AddAsync(_lesson.Id, new AddLessonCommentRequest("Still posted", null));
        var reacted = await _teacherService.SetReactionAsync(_lesson.Id, comment.Id, new SetReactionRequest("👍"));

        Assert.Equal("Still posted", comment.Body);
        Assert.Equal(1, Assert.Single(reacted.Reactions).Count);
    }

    public void Dispose() => _db.Dispose();
}
