using Hangfire;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;

namespace TeacherOS.Api.Jobs;

/// <summary>
/// AI-grades the essay answers of one submitted attempt off the request path: the student's
/// submit returns at once and the grades land a few seconds later. Mirrors
/// <see cref="DocumentIngestionJob"/> — identity is captured at enqueue time and
/// re-established here because Hangfire runs with no HTTP principal. A no-op when the
/// attempt has nothing eligible (no essay questions with a model answer).
/// </summary>
public sealed class EssayGradingJob(
    IExecutionContextOverride executionContext,
    IEssayGradingService essayGrading)
{
    // Only pending answers are touched (never a teacher's score), so a retry after a transient
    // provider failure is safe — but capped so a spent quota doesn't re-call the model all day.
    [AutomaticRetry(Attempts = 2)]
    public async Task RunAsync(Guid attemptId, Guid tenantId, Guid userId, string[] roles, CancellationToken ct)
    {
        executionContext.Set(tenantId, userId == Guid.Empty ? null : userId, roles);
        await essayGrading.GradeAttemptAsync(attemptId, new AiGradeRequest(), ct);
    }
}
