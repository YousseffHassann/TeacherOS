using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Abstractions;

/// <summary>A single push of pipeline progress for one document.</summary>
public sealed record DocumentProcessingUpdate(
    Guid DocumentId,
    DocumentProcessingStatus Status,
    string? Detail,
    int ExtractedQuestionCount);

/// <summary>
/// Broadcasts extraction-pipeline progress to the teacher's UI. The API implements this
/// over SignalR; the application layer stays transport-agnostic.
/// </summary>
public interface IDocumentProcessingNotifier
{
    Task NotifyAsync(Guid tenantId, DocumentProcessingUpdate update, CancellationToken ct = default);
}
