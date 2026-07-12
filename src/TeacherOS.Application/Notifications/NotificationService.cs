using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Notifications;

public sealed record MyNotificationDto(
    Guid Id, NotificationType Type, string Title, string Message,
    DateTime CreatedAtUtc, bool IsRead);

public sealed record AnnouncementRequest(Guid? GroupId, string Title, string Body);

/// <summary>One tap-to-send WhatsApp contact (wa.me link with the message prefilled).</summary>
public sealed record WhatsAppContactDto(string Name, string Phone, string Link);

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
    IPaymentService paymentService,
    INotificationDispatcher dispatcher,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<AppOptions> appOptions,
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
                r.Notification.Message, r.Notification.CreatedAtUtc, r.IsRead))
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
        var parentUserIds = await studentParents.Query()
            .Where(l => l.StudentId == studentId)
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => p.UserId)
            .Where(userId => userId != null)
            .Select(userId => userId!.Value)
            .ToListAsync(ct);
        if (parentUserIds.Count == 0) return;

        await CreateAndDispatchAsync(
            NotificationType.AbsenceAlert,
            "Absence alert",
            $"{student.FullName} was marked absent on {sessionDateUtc:yyyy-MM-dd}.",
            parentUserIds, ct);
    }

    /// <summary>WhatsApp has no send API here — wa.me links let staff tap-to-send the
    /// same message to each family contact that has a phone number on file.</summary>
    private async Task<List<WhatsAppContactDto>> FamilyWhatsAppContactsAsync(
        IReadOnlyCollection<Guid> studentIds, string message, CancellationToken ct)
    {
        var studentContacts = await students.Query()
            .Where(s => studentIds.Contains(s.Id) && s.PhoneNumber != null && s.PhoneNumber != "")
            .Select(s => new { s.FirstName, s.LastName, s.PhoneNumber })
            .ToListAsync(ct);
        var parentContacts = await studentParents.Query()
            .Where(l => studentIds.Contains(l.StudentId))
            .Join(parents.Query(), l => l.ParentId, p => p.Id,
                (l, p) => new { p.FirstName, p.LastName, p.PhoneNumber })
            .Where(p => p.PhoneNumber != null && p.PhoneNumber != "")
            .Distinct()
            .ToListAsync(ct);

        var countryCode = appOptions.Value.DefaultPhoneCountryCode;
        return studentContacts.Concat(parentContacts)
            .DistinctBy(c => c.PhoneNumber)
            .Select(c => new
            {
                Name = $"{c.FirstName} {c.LastName}",
                c.PhoneNumber,
                Link = WhatsAppLink.TryBuild(c.PhoneNumber, countryCode, message)
            })
            .Where(c => c.Link is not null)
            .Select(c => new WhatsAppContactDto(c.Name, c.PhoneNumber!, c.Link!))
            .ToList();
    }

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
        NotificationType type, string title, string message, IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0) return 0;

        var notification = new Notification
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            Type = type,
            Title = title,
            Message = message,
            CreatedAtUtc = clock.UtcNow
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
