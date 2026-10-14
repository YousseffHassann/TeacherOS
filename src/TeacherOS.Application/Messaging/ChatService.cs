using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Messaging;

public interface IChatService
{
    /// <summary>The tenant's shared staff inbox, newest activity first.</summary>
    Task<PagedResult<ConversationListItemDto>> GetConversationsAsync(int page, int pageSize, CancellationToken ct = default);
    /// <summary>Staff opens (or returns the existing) thread with a student or a parent.</summary>
    Task<ConversationDto> StartConversationAsync(StartConversationRequest request, CancellationToken ct = default);
    /// <summary>The signed-in student's/parent's own thread with the center, created on first visit.</summary>
    Task<ConversationDto> GetMyConversationAsync(CancellationToken ct = default);
    /// <summary>Oldest→newest slice of up to <paramref name="take"/> messages sent before <paramref name="beforeUtc"/>.</summary>
    Task<IReadOnlyList<ChatMessageDto>> GetMessagesAsync(Guid conversationId, DateTime? beforeUtc, int take, CancellationToken ct = default);
    Task<ChatMessageDto> SendMessageAsync(Guid conversationId, SendMessageRequest request, CancellationToken ct = default);
    Task MarkReadAsync(Guid conversationId, CancellationToken ct = default);
    /// <summary>Unread messages addressed to the caller's side, for the nav badge.</summary>
    Task<int> GetUnreadCountAsync(CancellationToken ct = default);
}

public sealed class ChatService(
    IRepository<Conversation> conversations,
    IRepository<ChatMessage> messages,
    IRepository<Student> students,
    IRepository<Parent> parents,
    IRepository<User> users,
    IRepository<UserRole> userRoles,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IChatRealtimeNotifier notifier,
    IChatPushNotifier pushNotifier,
    IValidator<SendMessageRequest> sendValidator) : IChatService
{
    private const int PreviewLength = 200;
    private const int MaxTake = 100;

    private bool IsStaff =>
        currentUser.IsInRole(RoleNames.Teacher) ||
        currentUser.IsInRole(RoleNames.CenterAdmin) ||
        currentUser.IsInRole(RoleNames.PlatformAdmin);

    public async Task<PagedResult<ConversationListItemDto>> GetConversationsAsync(int page, int pageSize, CancellationToken ct = default)
    {
        if (!IsStaff) throw new ForbiddenAccessException();

        return await conversations.Query()
            // Threads of soft-deleted students/parents disappear with their owner, like
            // everywhere else in the app. (The navigations are query-filtered, so a
            // deleted profile reads as null here.)
            .Where(c => c.Student != null || c.Parent != null)
            .OrderByDescending(c => c.LastMessageAtUtc).ThenByDescending(c => c.Id)
            .Select(c => new ConversationListItemDto(
                c.Id, c.ParticipantType, c.ParticipantUserId, c.StudentId, c.ParentId,
                c.Student != null
                    ? c.Student.FirstName + " " + c.Student.LastName
                    : c.Parent!.FirstName + " " + c.Parent.LastName,
                c.Student != null ? (c.Student.FirstNameAr + " " + c.Student.LastNameAr).Trim() : null,
                c.LastMessageAtUtc, c.LastMessagePreview,
                c.Messages.Count(m => !m.SentByStaff &&
                    (c.StaffLastReadAtUtc == null || m.SentAtUtc > c.StaffLastReadAtUtc))))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<ConversationDto> StartConversationAsync(StartConversationRequest request, CancellationToken ct = default)
    {
        if (!IsStaff) throw new ForbiddenAccessException();
        if ((request.StudentId is null) == (request.ParentId is null))
            throw new ConflictException(ValidationMessages.L(
                "Choose exactly one student or parent to message.",
                "اختر طالبًا واحدًا أو ولي أمر واحدًا للمراسلة."));

        if (request.StudentId is { } studentId)
        {
            var student = await students.Query().FirstOrDefaultAsync(s => s.Id == studentId, ct)
                ?? throw new NotFoundException(nameof(Student), studentId);
            if (student.UserId is not { } userId)
                throw new ConflictException(ValidationMessages.L(
                    "This student has no portal account yet — create one first.",
                    "لا يوجد حساب بوابة لهذا الطالب — أنشئ حسابًا أولًا."));
            return await GetOrCreateAsync(ConversationParticipantType.Student, userId, student.Id, null, ct);
        }

        var parent = await parents.Query().FirstOrDefaultAsync(p => p.Id == request.ParentId, ct)
            ?? throw new NotFoundException(nameof(Parent), request.ParentId!);
        if (parent.UserId is not { } parentUserId)
            throw new ConflictException(ValidationMessages.L(
                "This parent has no portal account yet — create one first.",
                "لا يوجد حساب بوابة لولي الأمر — أنشئ حسابًا أولًا."));
        return await GetOrCreateAsync(ConversationParticipantType.Parent, parentUserId, null, parent.Id, ct);
    }

    public async Task<ConversationDto> GetMyConversationAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();

        if (currentUser.IsInRole(RoleNames.Student))
        {
            var student = await students.Query().FirstOrDefaultAsync(s => s.UserId == userId, ct)
                ?? throw new ForbiddenAccessException(ValidationMessages.L(
                    "No student profile is linked to this account.",
                    "لا يوجد ملف طالب مرتبط بهذا الحساب."));
            return await GetOrCreateAsync(ConversationParticipantType.Student, userId, student.Id, null, ct);
        }

        if (currentUser.IsInRole(RoleNames.Parent))
        {
            var parent = await parents.Query().FirstOrDefaultAsync(p => p.UserId == userId, ct)
                ?? throw new ForbiddenAccessException(ValidationMessages.L(
                    "No parent profile is linked to this account.",
                    "لا يوجد ملف ولي أمر مرتبط بهذا الحساب."));
            return await GetOrCreateAsync(ConversationParticipantType.Parent, userId, null, parent.Id, ct);
        }

        throw new ForbiddenAccessException();
    }

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessagesAsync(Guid conversationId, DateTime? beforeUtc, int take, CancellationToken ct = default)
    {
        await RequireConversationAsync(conversationId, ct);
        take = Math.Clamp(take, 1, MaxTake);

        var query = messages.Query().Where(m => m.ConversationId == conversationId);
        if (beforeUtc is { } before)
            query = query.Where(m => m.SentAtUtc < before);

        // Correlated name lookup instead of an inner join: a message must not vanish from
        // the thread when its sender's User row is soft-deleted.
        var slice = await query
            .OrderByDescending(m => m.SentAtUtc).ThenByDescending(m => m.Id)
            .Take(take)
            .Select(m => new
            {
                m.Id, m.ConversationId, m.SenderUserId, m.SentByStaff, m.Body, m.SentAtUtc,
                Sender = users.Query().Where(u => u.Id == m.SenderUserId)
                    .Select(u => new { Name = u.FirstName + " " + u.LastName, NameAr = (u.FirstNameAr + " " + u.LastNameAr).Trim() })
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        slice.Reverse();
        return slice.Select(m => new ChatMessageDto(
            m.Id, m.ConversationId, m.SenderUserId, m.SentByStaff,
            m.Sender?.Name ?? "",
            string.IsNullOrWhiteSpace(m.Sender?.NameAr) ? null : m.Sender.NameAr,
            m.Body, m.SentAtUtc)).ToList();
    }

    public async Task<ChatMessageDto> SendMessageAsync(Guid conversationId, SendMessageRequest request, CancellationToken ct = default)
    {
        await sendValidator.ValidateAndThrowAsync(request, ct);
        var conversation = await RequireConversationAsync(conversationId, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var sentByStaff = IsStaff;

        // Portal senders must still hold a live profile: deactivated/soft-deleted
        // students (and deleted parents) lose write access like everywhere else.
        if (!sentByStaff)
        {
            var participantAlive = conversation.StudentId is { } sid
                ? await students.Query().AnyAsync(s => s.Id == sid && s.IsActive, ct)
                : await parents.Query().AnyAsync(p => p.Id == conversation.ParentId, ct);
            if (!participantAlive)
                throw new ForbiddenAccessException(ValidationMessages.L(
                    "Your account is inactive — contact your center.",
                    "حسابك غير نشط — تواصل مع السنتر."));
        }

        var body = request.Body.Trim();
        var now = clock.UtcNow;

        var message = new ChatMessage
        {
            TenantId = conversation.TenantId,
            ConversationId = conversation.Id,
            SenderUserId = userId,
            SentByStaff = sentByStaff,
            Body = body,
            SentAtUtc = now,
        };
        await messages.AddAsync(message, ct);

        conversation.LastMessageAtUtc = now;
        conversation.LastMessagePreview = TruncatePreview(body);
        // Replying implies the sender's side has seen the thread up to this moment.
        if (sentByStaff) conversation.StaffLastReadAtUtc = now;
        else conversation.ParticipantLastReadAtUtc = now;

        await unitOfWork.SaveChangesAsync(ct);

        var sender = await users.Query()
            .Where(u => u.Id == userId)
            .Select(u => new { u.FirstName, u.LastName, u.FirstNameAr, u.LastNameAr })
            .FirstAsync(ct);
        var dto = new ChatMessageDto(
            message.Id, conversation.Id, userId, sentByStaff,
            $"{sender.FirstName} {sender.LastName}",
            $"{sender.FirstNameAr} {sender.LastNameAr}".Trim(),
            message.Body, message.SentAtUtc);

        await notifier.MessageSentAsync(conversation.TenantId, conversation.ParticipantUserId, dto, ct);

        // The other side also gets it on their devices, app open or not: a staff reply goes to
        // the participant, a portal message to every teacher/admin sharing the inbox.
        IReadOnlyCollection<Guid> recipients = sentByStaff
            ? [conversation.ParticipantUserId]
            : await StaffUserIdsAsync(conversation.TenantId, ct);
        await pushNotifier.MessageSentAsync(conversation.TenantId, recipients, dto, ct);
        return dto;
    }

    public async Task MarkReadAsync(Guid conversationId, CancellationToken ct = default)
    {
        var conversation = await RequireConversationAsync(conversationId, ct);
        if (IsStaff) conversation.StaffLastReadAtUtc = clock.UtcNow;
        else conversation.ParticipantLastReadAtUtc = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<int> GetUnreadCountAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();

        if (IsStaff)
            return await conversations.Query().UnreadByStaff().CountAsync(ct);

        return await conversations.Query()
            .Where(c => c.ParticipantUserId == userId)
            .UnreadByParticipant()
            .CountAsync(ct);
    }

    /// <summary>The center's active teachers and admins — everyone the shared inbox belongs to
    /// (an assistant carries the Teacher role too).</summary>
    private async Task<List<Guid>> StaffUserIdsAsync(Guid tenantId, CancellationToken ct) =>
        await userRoles.Query()
            .Where(ur => ur.Role!.Name == RoleNames.Teacher || ur.Role.Name == RoleNames.CenterAdmin)
            .Join(users.Query().Where(u => u.TenantId == tenantId && u.IsActive),
                ur => ur.UserId, u => u.Id, (_, u) => u.Id)
            .Distinct()
            .ToListAsync(ct);

    /// <summary>Staff reach any thread in the tenant; portal users only their own.</summary>
    private async Task<Conversation> RequireConversationAsync(Guid conversationId, CancellationToken ct)
    {
        var conversation = await conversations.Query()
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            ?? throw new NotFoundException(nameof(Conversation), conversationId);
        if (!IsStaff && conversation.ParticipantUserId != currentUser.UserId)
            throw new NotFoundException(nameof(Conversation), conversationId);
        return conversation;
    }

    private async Task<ConversationDto> GetOrCreateAsync(
        ConversationParticipantType type, Guid participantUserId, Guid? studentId, Guid? parentId, CancellationToken ct)
    {
        var conversation = await conversations.Query()
            .FirstOrDefaultAsync(c => c.ParticipantUserId == participantUserId, ct);
        if (conversation is null)
        {
            conversation = new Conversation
            {
                TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(),
                ParticipantType = type,
                ParticipantUserId = participantUserId,
                StudentId = studentId,
                ParentId = parentId,
                LastMessageAtUtc = clock.UtcNow,
            };
            await conversations.AddAsync(conversation, ct);
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Concurrent first-open raced the unique (tenant, participant) index —
                // adopt the thread the other request created.
                unitOfWork.DiscardChanges();
                conversation = await conversations.Query()
                    .FirstAsync(c => c.ParticipantUserId == participantUserId, ct);
            }
        }

        var name = studentId is not null || conversation.StudentId is not null
            ? await students.Query().Where(s => s.Id == (studentId ?? conversation.StudentId))
                .Select(s => new { Name = s.FirstName + " " + s.LastName, NameAr = (s.FirstNameAr + " " + s.LastNameAr).Trim() })
                .FirstAsync(ct)
            : await parents.Query().Where(p => p.Id == (parentId ?? conversation.ParentId))
                .Select(p => new { Name = p.FirstName + " " + p.LastName, NameAr = "" })
                .FirstAsync(ct);

        var unread = IsStaff
            ? await messages.Query().CountAsync(m => m.ConversationId == conversation.Id && !m.SentByStaff &&
                (conversation.StaffLastReadAtUtc == null || m.SentAtUtc > conversation.StaffLastReadAtUtc), ct)
            : await messages.Query().CountAsync(m => m.ConversationId == conversation.Id && m.SentByStaff &&
                (conversation.ParticipantLastReadAtUtc == null || m.SentAtUtc > conversation.ParticipantLastReadAtUtc), ct);

        return new ConversationDto(
            conversation.Id, conversation.ParticipantType, conversation.ParticipantUserId,
            conversation.StudentId, conversation.ParentId,
            name.Name, string.IsNullOrWhiteSpace(name.NameAr) ? null : name.NameAr, unread);
    }

    /// <summary>Length-limited, but never splitting a surrogate pair (e.g. an emoji) in half.</summary>
    private static string TruncatePreview(string body)
    {
        if (body.Length <= PreviewLength) return body;
        var cut = PreviewLength;
        if (char.IsHighSurrogate(body[cut - 1])) cut--;
        return body[..cut];
    }
}

public sealed class SendMessageRequestValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageRequestValidator()
    {
        RuleFor(x => x.Body)
            .Must(b => !string.IsNullOrWhiteSpace(b))
            .WithMessage(ValidationMessages.L("The message cannot be empty.", "لا يمكن إرسال رسالة فارغة."))
            .MaximumLength(4000)
            .WithMessage(ValidationMessages.L("The message is too long (4000 characters max).", "الرسالة طويلة جدًا (الحد الأقصى 4000 حرف)."));
    }
}
