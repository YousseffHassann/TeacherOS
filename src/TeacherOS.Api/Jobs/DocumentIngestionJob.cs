using Hangfire;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.QuestionBank;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// Hangfire entry point for the extraction pipeline. Because the job runs with no HTTP
/// request, it first re-establishes the tenant/user scope from the arguments captured at
/// enqueue time, then delegates to the ingestion service. Hangfire resolves this class from
/// a fresh DI scope per execution, so the override, DbContext, and services all align.
/// </summary>
public sealed class DocumentIngestionJob(
    IExecutionContextOverride executionContext,
    IDocumentIngestionService ingestion)
{
    // The pipeline is idempotent (it replaces a document's questions), so a few retries are
    // safe for transient DB/SignalR hiccups — but capped so a deterministic failure (e.g. an
    // AI response that won't parse) doesn't re-call the model ten times.
    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(Guid documentId, Guid tenantId, Guid userId, string[] roles, CancellationToken ct)
    {
        executionContext.Set(tenantId, userId == Guid.Empty ? null : userId, roles);
        await ingestion.ProcessAsync(documentId, ct);
    }
}
