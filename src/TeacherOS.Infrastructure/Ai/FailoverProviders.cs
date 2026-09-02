using System.ClientModel;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// Tracks an ordered set of interchangeable providers and which are temporarily "down" — quota
/// spent or unreachable. Enumerates healthy providers first (in priority order), then any still
/// cooling as a last resort, so a fully-cooled set is still attempted rather than dead-ending.
/// Shared by the completion and embedding failover wrappers; safe for concurrent use.
/// </summary>
internal sealed class ProviderRotation<T>(IReadOnlyList<(string Label, T Provider)> candidates, IClock clock)
{
    private readonly ConcurrentDictionary<string, DateTime> _downUntil = new();

    /// <summary>Healthy providers first (priority order), then still-cooling ones (priority order).</summary>
    public IEnumerable<(string Label, T Provider)> Ordered()
    {
        var now = clock.UtcNow;
        bool Available((string Label, T Provider) c) =>
            !_downUntil.TryGetValue(c.Label, out var until) || now >= until;
        return candidates.Where(Available).Concat(candidates.Where(c => !Available(c)));
    }

    /// <summary>Sideline a provider for <paramref name="cooldown"/> so later calls skip straight
    /// to a healthy one instead of paying its failing round-trip every time.</summary>
    public void Penalize(string label, TimeSpan cooldown) => _downUntil[label] = clock.UtcNow + cooldown;

    /// <summary>A provider just succeeded — clear any cooldown so it's preferred again.</summary>
    public void Heal(string label) => _downUntil.TryRemove(label, out _);
}

/// <summary>
/// Fails over across an ordered list of completion providers: it returns the first success, and
/// on a spent quota or an unreachable provider it sidelines that one (briefly for an outage,
/// longer for a daily quota) and tries the next. Only when every provider is exhausted does it
/// surface an error — preferring the clean quota "try later" over a raw provider failure.
/// </summary>
public sealed class FailoverCompletionProvider(
    IReadOnlyList<(string Label, IAiCompletionProvider Provider)> candidates,
    IClock clock,
    ILogger<FailoverCompletionProvider> logger) : IAiCompletionProvider
{
    // A daily quota won't clear for hours, so park it long; a transient outage may clear soon.
    private static readonly TimeSpan QuotaCooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DownCooldown = TimeSpan.FromSeconds(90);

    private readonly ProviderRotation<IAiCompletionProvider> _rotation = new(candidates, clock);

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
    {
        AiQuotaExceededException? quota = null;
        Exception? last = null;
        foreach (var (label, provider) in _rotation.Ordered())
        {
            try
            {
                var result = await provider.CompleteAsync(prompt, ct);
                _rotation.Heal(label);
                return result;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // genuine caller cancellation — not a provider fault, don't fail over
            }
            catch (AiQuotaExceededException ex)
            {
                quota = ex;
                last = ex;
                _rotation.Penalize(label, QuotaCooldown);
                logger.LogWarning("AI completion provider '{Label}' quota exhausted; failing over.", label);
            }
            catch (Exception ex)
            {
                last = ex;
                _rotation.Penalize(label, DownCooldown);
                logger.LogWarning(ex, "AI completion provider '{Label}' failed; failing over.", label);
            }
        }

        // Every provider is down. Surface a quota error if any hit one (clean 429 "try later"),
        // otherwise the last raw failure.
        throw quota ?? last ?? new InvalidOperationException("No AI completion provider is configured.");
    }
}

/// <summary>
/// Chat counterpart of <see cref="FailoverCompletionProvider"/> for the assistant seam: same
/// rotation and cooldown rules across an ordered list of chat providers. Two chat-specific rules:
/// the underlying vendor SDKs throw their own exception types rather than
/// <see cref="AiQuotaExceededException"/>, so a daily quota is also recognized from a 429
/// <see cref="ClientResultException"/>; and a STREAMING call only fails over while nothing has
/// reached the caller yet — once text has been streamed, replaying from another provider would
/// duplicate it in the UI, so the failure surfaces as-is (the provider is still parked, so the
/// next request goes elsewhere).
/// </summary>
public sealed class FailoverChatProvider(
    IReadOnlyList<(string Label, IAiChatProvider Provider)> candidates,
    IClock clock,
    ILogger<FailoverChatProvider> logger) : IAiChatProvider
{
    private static readonly TimeSpan QuotaCooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DownCooldown = TimeSpan.FromSeconds(90);

    private readonly ProviderRotation<IAiChatProvider> _rotation = new(candidates, clock);

    public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default) =>
        RunAsync(p => p.ChatAsync(request, ct), ct);

    public Task<AiChatResponse> ChatStreamingAsync(
        AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
    {
        var streamed = false;
        return RunAsync(
            p => p.ChatStreamingAsync(
                request,
                async (delta, token) => { streamed = true; await onTextDelta(delta, token); },
                ct),
            ct,
            abortFailover: () => streamed);
    }

    private async Task<AiChatResponse> RunAsync(
        Func<IAiChatProvider, Task<AiChatResponse>> call,
        CancellationToken ct,
        Func<bool>? abortFailover = null)
    {
        AiQuotaExceededException? quota = null;
        Exception? last = null;
        foreach (var (label, provider) in _rotation.Ordered())
        {
            try
            {
                var result = await call(provider);
                _rotation.Heal(label);
                return result;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // genuine caller cancellation — not a provider fault, don't fail over
            }
            catch (Exception ex)
            {
                var isQuota = IsQuota(ex);
                if (isQuota) quota = ex as AiQuotaExceededException ?? new AiQuotaExceededException();
                last = ex;
                _rotation.Penalize(label, isQuota ? QuotaCooldown : DownCooldown);
                if (abortFailover?.Invoke() == true)
                {
                    logger.LogWarning(ex,
                        "AI chat provider '{Label}' failed mid-stream; not failing over (text already reached the caller).",
                        label);
                    throw;
                }
                logger.LogWarning(ex, "AI chat provider '{Label}' failed; failing over.", label);
            }
        }

        throw quota ?? last ?? new InvalidOperationException("No AI chat provider is configured.");
    }

    private static bool IsQuota(Exception ex) =>
        ex is AiQuotaExceededException
        || (ex is ClientResultException { Status: 429 } && AiProviderErrors.IsDailyQuota(ex.Message));
}

/// <summary>Embedding counterpart of <see cref="FailoverCompletionProvider"/>: same rotation and
/// cooldown rules across an ordered list of embedding providers.</summary>
public sealed class FailoverEmbeddingProvider(
    IReadOnlyList<(string Label, IEmbeddingProvider Provider)> candidates,
    IClock clock,
    ILogger<FailoverEmbeddingProvider> logger) : IEmbeddingProvider
{
    private static readonly TimeSpan QuotaCooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DownCooldown = TimeSpan.FromSeconds(90);

    private readonly ProviderRotation<IEmbeddingProvider> _rotation = new(candidates, clock);

    public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken ct = default) =>
        RunAsync(p => p.EmbedAsync(text, ct), ct);

    public Task<IReadOnlyList<EmbeddingResult>> EmbedBatchAsync(
        IReadOnlyList<string> texts, CancellationToken ct = default) =>
        RunAsync(p => p.EmbedBatchAsync(texts, ct), ct);

    private async Task<TResult> RunAsync<TResult>(
        Func<IEmbeddingProvider, Task<TResult>> call, CancellationToken ct)
    {
        AiQuotaExceededException? quota = null;
        Exception? last = null;
        foreach (var (label, provider) in _rotation.Ordered())
        {
            try
            {
                var result = await call(provider);
                _rotation.Heal(label);
                return result;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (AiQuotaExceededException ex)
            {
                quota = ex;
                last = ex;
                _rotation.Penalize(label, QuotaCooldown);
                logger.LogWarning("Embedding provider '{Label}' quota exhausted; failing over.", label);
            }
            catch (Exception ex)
            {
                last = ex;
                _rotation.Penalize(label, DownCooldown);
                logger.LogWarning(ex, "Embedding provider '{Label}' failed; failing over.", label);
            }
        }

        throw quota ?? last ?? new InvalidOperationException("No embedding provider is configured.");
    }
}
