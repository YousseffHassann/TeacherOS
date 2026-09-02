using Microsoft.Extensions.Logging.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class FailoverChatProviderTests
{
    private static readonly AiChatRequest Request = new("system", [new AiChatTurn(AiChatRole.User, "hi")], []);

    private static FailoverChatProvider Build(FakeClock clock, params (string, IAiChatProvider)[] candidates) =>
        new(candidates, clock, NullLogger<FailoverChatProvider>.Instance);

    [Fact]
    public async Task ChatAsync_PrimaryDown_FailsOverToFallback()
    {
        var primary = new ScriptedChatProvider(() => throw new InvalidOperationException("down"));
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("ok", [], "m2"));

        var result = await Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback))
            .ChatAsync(Request);

        Assert.Equal("ok", result.Text);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task ChatAsync_QuotaOnPrimary_ParksItForSubsequentCalls()
    {
        var clock = new FakeClock();
        var primary = new ScriptedChatProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("ok", [], "m2"));
        var sut = Build(clock, ("primary-key1", primary), ("primary-key2", fallback));

        await sut.ChatAsync(Request); // primary tried once, then parked
        await sut.ChatAsync(Request); // within cooldown → straight to fallback

        Assert.Equal(1, primary.Calls);
        Assert.Equal(2, fallback.Calls);
    }

    [Fact]
    public async Task ChatAsync_AllQuotaExhausted_ThrowsQuotaException()
    {
        var primary = new ScriptedChatProvider(() => throw new AiQuotaExceededException());
        var fallback = new ScriptedChatProvider(() => throw new AiQuotaExceededException());

        await Assert.ThrowsAsync<AiQuotaExceededException>(
            () => Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback)).ChatAsync(Request));
    }

    [Fact]
    public async Task Streaming_FailureBeforeAnyDelta_FailsOver()
    {
        var primary = new ScriptedChatProvider(() => throw new InvalidOperationException("down"));
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("streamed ok", [], "m2"));
        var deltas = new List<string>();

        var result = await Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback))
            .ChatStreamingAsync(Request, (d, _) => { deltas.Add(d); return Task.CompletedTask; });

        Assert.Equal("streamed ok", result.Text);
        Assert.Equal(["streamed ok"], deltas); // nothing duplicated — only the fallback streamed
    }

    [Fact]
    public async Task Streaming_FailureAfterDelta_DoesNotFailOver()
    {
        // The caller already rendered "partial…" — switching providers would replay the reply
        // from the start and duplicate text, so the failure must surface instead.
        var primary = new MidStreamFailingChatProvider("partial…");
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("ok", [], "m2"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback))
                .ChatStreamingAsync(Request, (_, _) => Task.CompletedTask));

        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task Streaming_MidStreamFailure_StillParksTheProviderForTheNextCall()
    {
        var primary = new MidStreamFailingChatProvider("partial…");
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("ok", [], "m2"));
        var sut = Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.ChatStreamingAsync(Request, (_, _) => Task.CompletedTask));
        var second = await sut.ChatAsync(Request); // primary is cooling → straight to fallback

        Assert.Equal("ok", second.Text);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task CallerCancellation_PropagatesWithoutFailingOver()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var primary = new ScriptedChatProvider(() => throw new OperationCanceledException());
        var fallback = new ScriptedChatProvider(() => new AiChatResponse("ok", [], "m2"));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Build(new FakeClock(), ("primary-key1", primary), ("primary-key2", fallback))
                .ChatAsync(Request, cts.Token));
        Assert.Equal(0, fallback.Calls);
    }

    private sealed class ScriptedChatProvider(Func<AiChatResponse> behavior) : IAiChatProvider
    {
        public int Calls { get; private set; }

        public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(behavior());
        }

        public async Task<AiChatResponse> ChatStreamingAsync(
            AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
        {
            Calls++;
            var response = behavior();
            if (response.Text is { Length: > 0 } text) await onTextDelta(text, ct);
            return response;
        }
    }

    /// <summary>Streams one delta, then dies — the "connection dropped mid-reply" shape.</summary>
    private sealed class MidStreamFailingChatProvider(string delta) : IAiChatProvider
    {
        public int Calls { get; private set; }

        public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default) =>
            throw new InvalidOperationException("down");

        public async Task<AiChatResponse> ChatStreamingAsync(
            AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
        {
            Calls++;
            await onTextDelta(delta, ct);
            throw new InvalidOperationException("stream dropped");
        }
    }
}
