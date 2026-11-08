using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Notifications;

/// <param name="RelatedEntityId">What the notification points at (a live lesson's or a
/// commented lesson's id), so the inbox can open it the way a tapped push does.</param>
public sealed record MyNotificationDto(
    Guid Id, NotificationType Type, string Title, string Message,
    DateTime CreatedAtUtc, bool IsRead, Guid? RelatedEntityId);

public sealed record AnnouncementRequest(Guid? GroupId, string Title, string Body);

/// <summary>One tap-to-send WhatsApp contact (wa.me link with the message prefilled).</summary>
public sealed record WhatsAppContactDto(string Name, string? NameAr, string Phone, string Link);

public sealed record ReminderResultDto(
    int NotifiedUsers,
    IReadOnlyList<WhatsAppContactDto>? WhatsAppContacts = null);

/// <summary>
/// Channel abstraction: in-app today, email/WhatsApp later. Implementations must be
/// idempotent per (notification, user).
/// </summary>
public interface INotificationDispatcher
{
    Task DispatchAsync(Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}

public interface INotificationService
{
    Task<PagedResult<MyNotificationDto>> GetMyAsync(int page, int pageSize, CancellationToken ct = default);
    Task<int> GetMyUnreadCountAsync(CancellationToken ct = default);
    Task MarkReadAsync(Guid notificationId, CancellationToken ct = default);
    Task MarkAllReadAsync(CancellationToken ct = default);

    /// <summary>Teacher announcement to a group (or the whole tenant): students + their parents.</summary>
    Task<ReminderResultDto> AnnounceAsync(AnnouncementRequest request, CancellationToken ct = default);
    /// <summary>Notifies every overdue student (and their parents) with the amount due.</summary>
    Task<ReminderResultDto> SendPaymentRemindersAsync(CancellationToken ct = default);
    /// <summary>Notifies students who have not submitted the assignment (and their parents).</summary>
    Task<ReminderResultDto> SendHomeworkRemindersAsync(Guid assignmentId, CancellationToken ct = default);
    /// <summary>Absence alert to a student's parents; called by attendance marking.</summary>
    Task NotifyAbsenceAsync(Guid studentId, DateTime sessionDateUtc, CancellationToken ct = default);
    /// <summary>Exam grade to a student's parents; called once an attempt is fully graded, and again
    /// (with <paramref name="isUpdate"/> set) whenever a final attempt's total is revised afterwards.</summary>
    Task NotifyExamGradedAsync(Guid studentId, string examTitle, decimal score, decimal maxScore, bool isUpdate = false, CancellationToken ct = default);
    /// <summary>Arena placement to a student's parents; called once when the host finishes the game.</summary>
    Task NotifyArenaResultAsync(Guid studentId, string arenaTitle, int rank, int playerCount, int xpEarned, CancellationToken ct = default);
    /// <summary>The weekly progress report to a student's parents, already written in the
    /// center's chosen language. Returns how many parents it reached (portal accounts
    /// notified plus phone-only parents messaged on WhatsApp).</summary>
    Task<int> SendProgressReportAsync(Guid studentId, string title, string message, CancellationToken ct = default);
    /// <summary>Receipt to the student + their parents after an online payment clears. Called by the
    /// gateway webhook (which runs under the tenant's execution-context scope).</summary>
    Task SendPaymentReceiptAsync(Guid studentId, decimal amount, string currencyCode, string referenceNumber, CancellationToken ct = default);
    /// <summary>"Your lesson is live now" to the lesson's students and their parents; called
    /// when a teacher starts a live session. On WhatsApp and Telegram it carries the link
    /// to the lesson.</summary>
    Task NotifyLiveLessonStartedAsync(Guid lessonId, string lessonTitle, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
    /// <summary>A new comment or reply in a lesson's discussion: <paramref name="repliedToUserId"/>
    /// (the parent comment's author) hears "replied to your comment", <paramref name="staffUserIds"/>
    /// hear "commented". <paramref name="authorName"/> is already in the caller's language.
    /// Inbox and device only; a tap opens the lesson's discussion.</summary>
    Task NotifyLessonCommentAsync(
        Guid lessonId, string lessonTitle, string authorName, string body,
        Guid? repliedToUserId, IReadOnlyCollection<Guid> staffUserIds, CancellationToken ct = default);
    /// <summary>Someone reacted to a comment; sent to the comment's author. Inbox and device only.</summary>
    Task NotifyLessonCommentReactionAsync(
        Guid lessonId, string lessonTitle, string reactorName, string emoji, string commentBody,
        Guid commentAuthorUserId, CancellationToken ct = default);
}

public sealed class NotificationService(
    IRepository<Notification> notifications,
    IRepository<NotificationRecipient> recipients,
    IRepository<Student> students,
    IRepository<StudentParent> studentParents,
    IRepository<Parent> parents,
    IRepository<GroupStudent> enrollments,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<Tenant> tenants,
    IWhatsAppSenderResolver whatsAppResolver,
    IOptions<AppOptions> appOptions,
    IPaymentService paymentService,
    INotificationDispatcher dispatcher,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    WhatsAppContactsBuilder whatsAppContacts,
    IValidator<AnnouncementRequest> announcementValidator) : INotificationService
{
    public async Task<PagedResult<MyNotificationDto>> GetMyAsync(int page, int pageSize, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        return await recipients.Query()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.Notification!.CreatedAtUtc)
            .Select(r => new MyNotificationDto(
                r.NotificationId, r.Notification!.Type, r.Notification.Title,
                r.Notification.Message, r.Notification.CreatedAtUtc, r.IsRead,
                r.Notification.RelatedEntityId))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<int> GetMyUnreadCountAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        return await recipients.Query().CountAsync(r => r.UserId == userId && !r.IsRead, ct);
    }

    public async Task MarkReadAsync(Guid notificationId, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var recipient = await recipients.Query()
            .FirstOrDefaultAsync(r => r.NotificationId == notificationId && r.UserId == userId, ct)
            ?? throw new NotFoundException(nameof(Notification), notificationId);
        recipient.IsRead = true;
        recipient.ReadAtUtc = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var unread = await recipients.Query()
            .Where(r => r.UserId == userId && !r.IsRead)
            .ToListAsync(ct);
        foreach (var recipient in unread)
        {
            recipient.IsRead = true;
            recipient.ReadAtUtc = clock.UtcNow;
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<ReminderResultDto> AnnounceAsync(AnnouncementRequest request, CancellationToken ct = default)
    {
        await announcementValidator.ValidateAndThrowAsync(request, ct);

        var studentsQuery = request.GroupId is { } groupId
            ? enrollments.Query()
                .Where(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active)
                .Select(e => e.Student!)
            : students.Query();

        var studentIds = await studentsQuery.Select(s => s.Id).ToListAsync(ct);
        var userIds = await FamilyUserIdsAsync(studentIds, ct);

        var count = await CreateAndDispatchAsync(
            NotificationType.Announcement, request.Title.Trim(), request.Body.Trim(), userIds, ct);
        var contacts = await FamilyWhatsAppContactsAsync(
            studentIds, $"{request.Title.Trim()}\n\n{request.Body.Trim()}", ct);
        return new ReminderResultDto(count, contacts);
    }

    public async Task<ReminderResultDto> SendPaymentRemindersAsync(CancellationToken ct = default)
    {
        var overdue = await paymentService.GetOverdueAsync(ct);
        var notified = 0;
        var contacts = new List<WhatsAppContactDto>();
        foreach (var status in overdue)
        {
            var message =
                $"Outstanding balance for {status.StudentName}: {status.Balance:0.##}. Please settle the fees.";
            var userIds = await FamilyUserIdsAsync([status.StudentId], ct);
            notified += await CreateAndDispatchAsync(
                NotificationType.PaymentReminder, "Payment reminder", message, userIds, ct);
            contacts.AddRange(await FamilyWhatsAppContactsAsync([status.StudentId], message, ct));
        }
        return new ReminderResultDto(notified, contacts);
    }

    public async Task<ReminderResultDto> SendHomeworkRemindersAsync(Guid assignmentId, CancellationToken ct = default)
    {
        var assignment = await assignments.GetByIdAsync(assignmentId, ct)
            ?? throw new NotFoundException(nameof(Assignment), assignmentId);

        var targeted = await enrollments.Query()
            .Where(e => e.Status == GroupStudentStatus.Active &&
                (assignment.GroupId == null
                    ? e.Group!.CourseId == assignment.CourseId
                    : e.GroupId == assignment.GroupId))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
        var submitted = await submissions.Query()
            .Where(s => s.AssignmentId == assignmentId)
            .Select(s => s.StudentId)
            .ToListAsync(ct);
        var missing = targeted.Except(submitted).ToList();

        var userIds = await FamilyUserIdsAsync(missing, ct);
        var due = assignment.DueDateUtc is { } d ? $" (due {d:yyyy-MM-dd})" : "";
        var message = $"\"{assignment.Title}\" has not been submitted yet{due}.";
        var count = await CreateAndDispatchAsync(
            NotificationType.HomeworkReminder, "Homework reminder", message, userIds, ct);
        var contacts = await FamilyWhatsAppContactsAsync(missing, message, ct);
        return new ReminderResultDto(count, contacts);
    }

    public async Task NotifyAbsenceAsync(Guid studentId, DateTime sessionDateUtc, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct);
        if (student is null) return;

        // Parents only — the student was absent, telling them adds nothing.
        await NotifyParentsAsync(
            studentId,
            NotificationType.AbsenceAlert,
            ValidationMessages.L("Absence alert", "تنبيه غياب"),
            ValidationMessages.L(
                $"{student.FullName} was marked absent on {sessionDateUtc:yyyy-MM-dd}.",
                $"تغيّب {ArabicOr(student)} عن حصة يوم {sessionDateUtc:yyyy-MM-dd}."),
            ct);
    }

    public async Task NotifyExamGradedAsync(
        Guid studentId, string examTitle, decimal score, decimal maxScore, bool isUpdate = false, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct);
        if (student is null) return;

        // Parents only — the student sees the score in their own portal.
        // A corrected score is worded as an update so parents don't read it as a duplicate of
        // the result they were first sent.
        var title = isUpdate
            ? ValidationMessages.L("Exam grade updated", "تحديث نتيجة الامتحان")
            : ValidationMessages.L("Exam grade posted", "نتيجة الامتحان");
        var message = isUpdate
            ? ValidationMessages.L(
                $"{student.FullName}'s grade in \"{examTitle}\" was updated to {score:0.##}/{maxScore:0.##}.",
                $"تم تعديل درجة {ArabicOr(student)} في امتحان \"{examTitle}\" إلى {score:0.##}/{maxScore:0.##}.")
            : ValidationMessages.L(
                $"{student.FullName} scored {score:0.##}/{maxScore:0.##} in \"{examTitle}\".",
                $"حصل {ArabicOr(student)} على {score:0.##}/{maxScore:0.##} في امتحان \"{examTitle}\".");

        await NotifyParentsAsync(studentId, NotificationType.GradePosted, title, message, ct);
    }

    public async Task NotifyArenaResultAsync(
        Guid studentId, string arenaTitle, int rank, int playerCount, int xpEarned, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct);
        if (student is null) return;

        var medal = rank switch { 1 => "🥇 ", 2 => "🥈 ", 3 => "🥉 ", _ => "🎮 " };
        await NotifyParentsAsync(
            studentId,
            NotificationType.ArenaResult,
            ValidationMessages.L(medal + "Arena result", medal + "نتيجة الساحة"),
            ValidationMessages.L(
                $"{student.FullName} finished #{rank} of {playerCount} in today's Arena \"{arenaTitle}\" and earned {xpEarned} XP.",
                $"حصل {ArabicOr(student)} على المركز {rank} من {playerCount} في ساحة \"{arenaTitle}\" اليوم وكسب {xpEarned} نقطة خبرة."),
            ct);
    }

    public async Task<int> SendProgressReportAsync(Guid studentId, string title, string message, CancellationToken ct = default)
    {
        var parentUserIds = await ParentUserIdsAsync(studentId, ct);
        var reached = parentUserIds.Count > 0
            ? await CreateAndDispatchAsync(NotificationType.ProgressReport, title, message, parentUserIds, ct)
            : 0;
        return reached + await WhatsAppParentsWithoutAccountsAsync(studentId, $"{title}\n\n{message}", ct);
    }

    /// <summary>
    /// A student's parents split into two disjoint groups: those with portal accounts get a
    /// stored notification (and every dispatcher channel with it); those with only a phone
    /// number on file get the same text straight to WhatsApp, since the dispatcher addresses
    /// user ids and would silently skip them.
    /// </summary>
    private async Task NotifyParentsAsync(
        Guid studentId, NotificationType type, string title, string message, CancellationToken ct)
    {
        var parentUserIds = await ParentUserIdsAsync(studentId, ct);
        if (parentUserIds.Count > 0)
            await CreateAndDispatchAsync(type, title, message, parentUserIds, ct);

        await WhatsAppParentsWithoutAccountsAsync(studentId, $"📢 {title}\n\n{message}", ct);
    }

    /// <summary>Detached, paced send — same ban-avoidance as WhatsAppNotificationDispatcher.
    /// Returns how many numbers it queued.</summary>
    private async Task<int> WhatsAppParentsWithoutAccountsAsync(Guid studentId, string text, CancellationToken ct)
    {
        if (currentUser.TenantId is not { } tenantId) return 0;

        var phones = await studentParents.Query()
            .Where(l => l.StudentId == studentId)
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => p)
            .Where(p => p.UserId == null && p.PhoneNumber != null && p.PhoneNumber != "")
            .Select(p => p.PhoneNumber!)
            .ToListAsync(ct);

        var countryCode = appOptions.Value.DefaultPhoneCountryCode;
        var numbers = phones
            .Select(phone => WhatsAppLink.TryNormalize(phone, countryCode))
            .Where(digits => digits is not null)
            .Select(digits => digits!)
            .Distinct()
            .ToList();
        if (numbers.Count == 0) return 0;

        var creds = await tenants.Query()
            .Where(t => t.Id == tenantId)
            .Select(t => new
            {
                t.Name, t.NameAr, t.WhatsAppGateway, t.WhatsAppIdInstance, t.WhatsAppApiToken, t.NexusWaInstanceId
            })
            .FirstOrDefaultAsync(ct);
        var route = whatsAppResolver.Resolve(creds?.WhatsAppGateway,
            creds?.WhatsAppIdInstance, creds?.WhatsAppApiToken, creds?.NexusWaInstanceId);
        if (!route.CanSend) return 0;
        text = MessageBranding.WithHeader(text, MessageBranding.CenterName(creds?.Name, creds?.NameAr));

        // Delay comes first so concurrent per-student calls (a whole class marked absent)
        // spread out instead of bursting. Only captured data crosses the boundary.
        _ = Task.Run(async () =>
        {
            foreach (var number in numbers)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(2500, 4500)));
                await route.SendAsync(number, text, CancellationToken.None);
            }
        }, CancellationToken.None);
        return numbers.Count;
    }

    public async Task SendPaymentReceiptAsync(
        Guid studentId, decimal amount, string currencyCode, string referenceNumber, CancellationToken ct = default)
    {
        var userIds = await FamilyUserIdsAsync([studentId], ct);
        await CreateAndDispatchAsync(
            NotificationType.PaymentReceipt,
            ValidationMessages.L("Payment received", "تم استلام الدفع"),
            ValidationMessages.L(
                $"We received {amount:0.##} {currencyCode}. Reference: {referenceNumber}.",
                $"تم استلام {amount:0.##} {currencyCode}. رقم المرجع: {referenceNumber}."),
            userIds, ct);
    }

    public async Task NotifyLiveLessonStartedAsync(
        Guid lessonId, string lessonTitle, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        var userIds = await FamilyUserIdsAsync(studentIds, ct);
        // The lesson is recorded on the notification so the chat channels can link to it.
        await CreateAndDispatchAsync(
            NotificationType.LiveLesson,
            ValidationMessages.L("🔴 Live lesson now", "🔴 حصة مباشرة الآن"),
            ValidationMessages.L(
                $"\"{lessonTitle}\" is live now — open the lesson to join.",
                $"الحصة \"{lessonTitle}\" مباشرة الآن — افتح الدرس للانضمام."),
            userIds, ct, nameof(Lesson), lessonId);
    }

    public async Task NotifyLessonCommentAsync(
        Guid lessonId, string lessonTitle, string authorName, string body,
        Guid? repliedToUserId, IReadOnlyCollection<Guid> staffUserIds, CancellationToken ct = default)
    {
        var excerpt = Excerpt(body);
        if (repliedToUserId is { } repliedTo)
            await CreateAndDispatchAsync(
                NotificationType.LessonComment,
                ValidationMessages.L("💬 New reply", "💬 رد جديد"),
                ValidationMessages.L(
                    $"{authorName} replied to your comment on \"{lessonTitle}\": {excerpt}",
                    $"ردّ {authorName} على تعليقك في درس \"{lessonTitle}\": {excerpt}"),
                [repliedTo], ct, nameof(Lesson), lessonId);

        // The replied-to author already heard about it in their own words.
        var staff = staffUserIds.Where(id => id != repliedToUserId).Distinct().ToList();
        await CreateAndDispatchAsync(
            NotificationType.LessonComment,
            ValidationMessages.L("💬 New comment", "💬 تعليق جديد"),
            ValidationMessages.L(
                $"{authorName} commented on \"{lessonTitle}\": {excerpt}",
                $"علّق {authorName} على درس \"{lessonTitle}\": {excerpt}"),
            staff, ct, nameof(Lesson), lessonId);
    }

    public async Task NotifyLessonCommentReactionAsync(
        Guid lessonId, string lessonTitle, string reactorName, string emoji, string commentBody,
        Guid commentAuthorUserId, CancellationToken ct = default)
    {
        var excerpt = Excerpt(commentBody);
        await CreateAndDispatchAsync(
            NotificationType.LessonCommentReaction,
            ValidationMessages.L($"{emoji} New reaction", $"{emoji} تفاعل جديد"),
            ValidationMessages.L(
                $"{reactorName} reacted {emoji} to your comment on \"{lessonTitle}\": {excerpt}",
                $"تفاعل {reactorName} بـ {emoji} مع تعليقك في درس \"{lessonTitle}\": {excerpt}"),
            [commentAuthorUserId], ct, nameof(Lesson), lessonId);
    }

    /// <summary>The opening of a comment on one line — enough to recognize it; the lesson has the rest.</summary>
    private static string Excerpt(string text)
    {
        const int max = 120;
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= max) return line;
        // Never cut between the two halves of an emoji.
        var cut = char.IsHighSurrogate(line[max - 1]) ? max - 1 : max;
        return line[..cut].TrimEnd() + "…";
    }

    private Task<List<WhatsAppContactDto>> FamilyWhatsAppContactsAsync(
        IReadOnlyCollection<Guid> studentIds, string message, CancellationToken ct) =>
        whatsAppContacts.ForFamiliesAsync(studentIds, message, ct);

    /// <summary>Arabic name when the student has one; used inside Arabic message bodies.</summary>
    private static string ArabicOr(Student student) =>
        string.IsNullOrWhiteSpace(student.FullNameAr) ? student.FullName : student.FullNameAr;

    /// <summary>Portal user ids of the student's linked parents only.</summary>
    private async Task<List<Guid>> ParentUserIdsAsync(Guid studentId, CancellationToken ct) =>
        await studentParents.Query()
            .Where(l => l.StudentId == studentId)
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => p.UserId)
            .Where(userId => userId != null)
            .Select(userId => userId!.Value)
            .ToListAsync(ct);

    /// <summary>Portal user ids of the students themselves plus their linked parents.</summary>
    private async Task<List<Guid>> FamilyUserIdsAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        var studentUserIds = await students.Query()
            .Where(s => studentIds.Contains(s.Id) && s.UserId != null)
            .Select(s => s.UserId!.Value)
            .ToListAsync(ct);
        var parentUserIds = await studentParents.Query()
            .Where(l => studentIds.Contains(l.StudentId))
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => p.UserId)
            .Where(userId => userId != null)
            .Select(userId => userId!.Value)
            .ToListAsync(ct);
        return studentUserIds.Concat(parentUserIds).Distinct().ToList();
    }

    private async Task<int> CreateAndDispatchAsync(
        NotificationType type, string title, string message, IReadOnlyCollection<Guid> userIds, CancellationToken ct,
        string? relatedEntityType = null, Guid? relatedEntityId = null)
    {
        if (userIds.Count == 0) return 0;

        var notification = new Notification
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            Type = type,
            Title = title,
            Message = message,
            CreatedAtUtc = clock.UtcNow,
            RelatedEntityType = relatedEntityType,
            RelatedEntityId = relatedEntityId
        };
        await notifications.AddAsync(notification, ct);
        foreach (var userId in userIds)
            await recipients.AddAsync(new NotificationRecipient { NotificationId = notification.Id, UserId = userId }, ct);
        await unitOfWork.SaveChangesAsync(ct);

        await dispatcher.DispatchAsync(notification, userIds, ct);
        return userIds.Count;
    }
}

public sealed class AnnouncementRequestValidator : AbstractValidator<AnnouncementRequest>
{
    public AnnouncementRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(2000);
    }
}

/// <summary>In-app storage already happened in the service; other channels plug in here.</summary>
public sealed class InAppNotificationDispatcher : INotificationDispatcher
{
    public Task DispatchAsync(Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) =>
        Task.CompletedTask; // rows in NotificationRecipients ARE the in-app channel
}
