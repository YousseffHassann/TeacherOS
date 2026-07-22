using Hangfire;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Knowledge;

namespace TeacherOS.Api.Jobs;

/// <summary>Background ingestion of a knowledge-base document (parse → chunk → embed).
/// Mirrors <see cref="DocumentIngestionJob"/>: identity is captured at enqueue time and
/// re-established here because Hangfire runs with no HTTP principal.</summary>
public sealed class KnowledgeIngestionJob(
    IExecutionContextOverride executionContext,
    IKnowledgeBaseService knowledgeBase)
{
    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(Guid documentId, Guid tenantId, Guid userId, string[] roles, CancellationToken ct)
    {
        executionContext.Set(tenantId, userId == Guid.Empty ? null : userId, roles);
        await knowledgeBase.ProcessAsync(documentId, ct);
    }
}
