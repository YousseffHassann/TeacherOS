using Microsoft.Extensions.Logging.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class FailoverCompletionProviderTests
{
    private static readonly AiPrompt Prompt = new(AiPromptKind.SummaryText, "system", "user", 100);

    private static FailoverCompletionProvider Build(FakeClock clock, params (string, IAiCompletionProvider)[] candidates) =>
        new(candidates, clock, NullLogger<FailoverCompletionProvider>.Instance);

    [Fact]
    public async Task PrimaryQuotaExhausted_FailsOverToFallback()
    {
        var primary = new ScriptedProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedProvider(() => new AiCompletion("ok", "m2"));

        var result = await Build(new FakeClock(), ("primary", primary), ("fallback1", fallback))
            .CompleteAsync(Prompt);

        Assert.Equal("ok", result.Text);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task PrimaryDown_FailsOverToFallback()
    {
        var primary = new ScriptedProvider(() => throw new InvalidOperationException("provider down"));
        var fallback = new ScriptedProvider(() => new AiCompletion("ok", "m2"));

        var result = await Build(new FakeClock(), ("primary", primary), ("fallback1", fallback))
            .CompleteAsync(Prompt);

        Assert.Equal("ok", result.Text);
    }

    [Fact]
    public async Task AfterQuota_SubsequentCallSkipsCooledPrimary()
    {
        var clock = new FakeClock();
        var primary = new ScriptedProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedProvider(() => new AiCompletion("ok", "m2"));
        var sut = Build(clock, ("primary", primary), ("fallback1", fallback));

        await sut.CompleteAsync(Prompt); // primary tried once, then parked
        await sut.CompleteAsync(Prompt); // within cooldown → straight to fallback

        Assert.Equal(1, primary.Calls); // NOT retried while cooling
        Assert.Equal(2, fallback.Calls);
    }

    [Fact]
    public async Task AfterCooldownExpires_PrimaryIsTriedAgain()
    {
        var clock = new FakeClock();
        var primary = new ScriptedProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedProvider(() => new AiCompletion("ok", "m2"));
        var sut = Build(clock, ("primary", primary), ("fallback1", fallback));

        await sut.CompleteAsync(Prompt);
        clock.UtcNow = clock.UtcNow.AddMinutes(31); // past the 30-minute quota cooldown

        await sut.CompleteAsync(Prompt);

        Assert.Equal(2, primary.Calls); // healed provider is preferred and retried
    }

    [Fact]
    public async Task AllProvidersQuotaExhausted_ThrowsQuotaException()
    {
        var primary = new ScriptedProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedProvider(() => throw new AiQuotaExceededException());

        await Assert.ThrowsAsync<AiQuotaExceededException>(
            () => Build(new FakeClock(), ("primary", primary), ("fallback1", fallback)).CompleteAsync(Prompt));
    }

    [Fact]
    public async Task QuotaThenDown_PrefersTheQuotaSignal()
    {
        // One provider quota'd, the other unreachable → surface the clean "try later" quota error.
        var primary = new ScriptedProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedProvider(() => throw new InvalidOperationException("down"));

        await Assert.ThrowsAsync<AiQuotaExceededException>(
            () => Build(new FakeClock(), ("primary", primary), ("fallback1", fallback)).CompleteAsync(Prompt));
    }

    [Fact]
    public async Task CallerCancellation_PropagatesWithoutFailingOver()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var primary = new ScriptedProvider(() => throw new OperationCanceledException());
        var fallback = new ScriptedProvider(() => new AiCompletion("ok", "m2"));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Build(new FakeClock(), ("primary", primary), ("fallback1", fallback)).CompleteAsync(Prompt, cts.Token));
        Assert.Equal(0, fallback.Calls); // cancellation is not a provider fault
    }

    private sealed class ScriptedProvider(Func<AiCompletion> behavior) : IAiCompletionProvider
    {
        public int Calls { get; private set; }

        public Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(behavior());
        }
    }
}
