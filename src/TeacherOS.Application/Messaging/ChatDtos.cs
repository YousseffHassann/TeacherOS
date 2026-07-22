using TeacherOS.Domain.Messaging;

namespace TeacherOS.Application.Messaging;

public sealed record ConversationListItemDto(
    Guid Id,
    ConversationParticipantType ParticipantType,
    Guid ParticipantUserId,
    Guid? StudentId,
    Guid? ParentId,
    string ParticipantName,
    string? ParticipantNameAr,
    DateTime LastMessageAtUtc,
    string? LastMessagePreview,
    int UnreadCount);

public sealed record ConversationDto(
    Guid Id,
    ConversationParticipantType ParticipantType,
    Guid ParticipantUserId,
    Guid? StudentId,
    Guid? ParentId,
    string ParticipantName,
    string? ParticipantNameAr,
    int UnreadCount);

public sealed record ChatMessageDto(
    Guid Id,
    Guid ConversationId,
    Guid SenderUserId,
    bool SentByStaff,
    string SenderName,
    string? SenderNameAr,
    string Body,
    DateTime SentAtUtc);

public sealed record SendMessageRequest(string Body);

/// <summary>Staff-initiated thread: exactly one of the two profile ids must be set.</summary>
public sealed record StartConversationRequest(Guid? StudentId, Guid? ParentId);
