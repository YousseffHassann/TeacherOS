using Microsoft.AspNetCore.SignalR;
using TeacherOS.Api.Hubs;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Api.Infrastructure;

/// <summary>SignalR implementation of the pipeline progress seam: broadcasts each update to
/// the document's tenant group.</summary>
public sealed class SignalRDocumentProcessingNotifier(IHubContext<DocumentProcessingHub> hub)
    : IDocumentProcessingNotifier
{
    public Task NotifyAsync(Guid tenantId, DocumentProcessingUpdate update, CancellationToken ct = default) =>
        hub.Clients
            .Group(DocumentProcessingHub.TenantGroup(tenantId))
            .SendAsync(DocumentProcessingHub.EventName, update, ct);
}
