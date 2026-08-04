using System.Text.Json;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Academics;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Ai.Assistant;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Scripted chat provider: returns queued responses in order.</summary>
internal sealed class FakeChatProvider : IAiChatProvider
{
    public Queue<AiChatResponse> Script { get; } = new();
    public List<AiChatRequest> Requests { get; } = [];

    public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        if (Script.Count == 0)
            return Task.FromResult(new AiChatResponse("Done.", [], "fake-model"));
        return Task.FromResult(Script.Dequeue());
    }

    public async Task<AiChatResponse> ChatStreamingAsync(
        AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
    {
        var response = await ChatAsync(request, ct);
        // Exercise the streaming callback exactly as a real provider would: emit the reply text.
        if (response.Text is { Length: > 0 } text) await onTextDelta(text, ct);
        return response;
    }
}

/// <summary>Records every progress push for assertions.</summary>
internal sealed class FakeProgressNotifier : IAssistantProgressNotifier
{
    public List<AssistantProgressUpdate> Updates { get; } = [];

    public Task NotifyAsync(Guid userId, AssistantProgressUpdate update, CancellationToken ct = default)
    {
        Updates.Add(update);
        return Task.CompletedTask;
    }
}

/// <summary>Read tool that records invocations.</summary>
internal sealed class FakeReadTool : IAssistantTool
{
    public int Invocations { get; private set; }
    public string Name => "fake_read";
    public string Description => "Fake read tool";
    public string ParametersJsonSchema => """{"type":"object","properties":{}}""";
    public string Summarize(JsonElement args) => "Read something";

    public Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        Invocations++;
        return Task.FromResult(new AssistantToolOutcome("""{"items":[1,2,3]}""", "Read 3 items"));
    }
}

/// <summary>Consequential tool that records invocations.</summary>
internal sealed class FakeWriteTool : IAssistantTool
{
    public int Invocations { get; private set; }
    public string Name => "fake_write";
    public string Description => "Fake consequential tool";
    public string ParametersJsonSchema => """{"type":"object","properties":{"what":{"type":"string"}}}""";
    public bool RequiresConfirmation => true;
    public string Summarize(JsonElement args) => "Write something important";

    public Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        Invocations++;
        return Task.FromResult(new AssistantToolOutcome("""{"ok":true}""", "Wrote it", "/somewhere"));
    }
}

public class AssistantServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeChatProvider _chat = new();
    private readonly FakeReadTool _readTool = new();
    private readonly FakeWriteTool _writeTool = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly FakeCurrentUser _user;
    private readonly FakeProgressNotifier _progress = new();
    private readonly AssistantService _service;

    public AssistantServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _user = new FakeCurrentUser { TenantId = _tenantId };
        var subjectService = new SubjectService(
            _db.Repo<Subject>(), _db.UnitOfWork, _user, new CreateSubjectRequestValidator());
        _service = new AssistantService(
            _db.Repo<AiConversation>(), _db.Repo<AiMessage>(), _db.Repo<AiToolExecution>(),
            [_readTool, _writeTool, new ListSubjectsTool(subjectService), new CreateSubjectTool(subjectService)],
            _chat, _db.UnitOfWork, _user, _clock, _progress,
            new SendAssistantMessageRequestValidator());
    }

    private static AiChatResponse ToolCall(string name, string args = "{}", string? text = null) =>
        new(text, [new AiToolCall($"call_{Guid.NewGuid():N}", name, args)], "fake-model");

    [Fact]
    public async Task PlainReply_CreatesConversationAndMessages()
    {
        _chat.Script.Enqueue(new AiChatResponse("Hello teacher!", [], "fake-model"));

        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "hi"));

        Assert.Single(thread.Messages);
        Assert.Equal("Hello teacher!", thread.Messages[0].Text);
        Assert.Null(thread.Pending);
        var full = await _service.GetThreadAsync(thread.ConversationId);
        Assert.Equal(2, full.Messages.Count); // user + assistant
    }

    [Fact]
    public async Task ReadTool_ExecutesWithoutConfirmation_AndLoopsToFinalReply()
    {
        _chat.Script.Enqueue(ToolCall("fake_read"));
        _chat.Script.Enqueue(new AiChatResponse("Found 3 items.", [], "fake-model"));

        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "read"));

        Assert.Equal(1, _readTool.Invocations);
        Assert.Null(thread.Pending);
        Assert.Equal("Found 3 items.", thread.Messages[^1].Text);
        var action = Assert.Single(thread.Messages[0].Actions);
        Assert.Equal("Succeeded", action.Status);
        // The tool result went back to the model on the second call.
        Assert.Contains(_chat.Requests[^1].Turns, t => t.Role == AiChatRole.Tool);
        // Live progress: thinking -> tool_running -> tool_done -> thinking -> text_delta.
        // The first round-trip is a tool call (no text to stream); the second streams the reply.
        Assert.Equal(["thinking", "tool_running", "tool_done", "thinking", "text_delta"],
            _progress.Updates.Select(u => u.Kind).ToArray());
        Assert.Equal("Found 3 items.", _progress.Updates[^1].Summary);
    }

    [Fact]
    public async Task ConfirmationTool_PausesWithoutExecuting()
    {
        _chat.Script.Enqueue(ToolCall("fake_write", """{"what":"x"}"""));

        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "write"));

        Assert.Equal(0, _writeTool.Invocations);
        Assert.NotNull(thread.Pending);
        Assert.Single(thread.Pending!.ExecutionIds);
        Assert.Contains("Write something important", thread.Pending.Description);
    }

    [Fact]
    public async Task ApprovedPending_Executes_AndResumesLoop()
    {
        _chat.Script.Enqueue(ToolCall("fake_write"));
        var paused = await _service.SendAsync(new SendAssistantMessageRequest(null, "write"));
        _chat.Script.Enqueue(new AiChatResponse("All done.", [], "fake-model"));

        var thread = await _service.ResolvePendingAsync(
            new ResolvePendingRequest(paused.Pending!.ExecutionIds, Approve: true));

        Assert.Equal(1, _writeTool.Invocations);
        Assert.Null(thread.Pending);
        Assert.Equal("All done.", thread.Messages[^1].Text);
        var full = await _service.GetThreadAsync(thread.ConversationId);
        var withActions = full.Messages.First(m => m.Actions.Count > 0);
        Assert.Equal("Succeeded", withActions.Actions[0].Status);
    }

    [Fact]
    public async Task RejectedPending_DoesNotExecute_AndModelIsTold()
    {
        _chat.Script.Enqueue(ToolCall("fake_write"));
        var paused = await _service.SendAsync(new SendAssistantMessageRequest(null, "write"));
        _chat.Script.Enqueue(new AiChatResponse("Understood, cancelled.", [], "fake-model"));

        var thread = await _service.ResolvePendingAsync(
            new ResolvePendingRequest(paused.Pending!.ExecutionIds, Approve: false));

        Assert.Equal(0, _writeTool.Invocations);
        var toolTurn = _chat.Requests[^1].Turns.Last(t => t.Role == AiChatRole.Tool);
        Assert.Contains(toolTurn.ToolResults!, r => r.IsError && r.ContentJson.Contains("declined"));
    }

    [Fact]
    public async Task NewMessage_RejectsStalePendingActions()
    {
        _chat.Script.Enqueue(ToolCall("fake_write"));
        var paused = await _service.SendAsync(new SendAssistantMessageRequest(null, "write"));
        _chat.Script.Enqueue(new AiChatResponse("Okay.", [], "fake-model"));

        await _service.SendAsync(new SendAssistantMessageRequest(paused.ConversationId, "never mind"));

        Assert.Equal(0, _writeTool.Invocations);
        await Assert.ThrowsAsync<TeacherOS.Application.Common.NotFoundException>(() =>
            _service.ResolvePendingAsync(new ResolvePendingRequest(paused.Pending!.ExecutionIds, true)));
    }

    [Fact]
    public async Task RealTool_CreateSubject_WritesThroughService()
    {
        _chat.Script.Enqueue(ToolCall("create_subject", """{"name":"Physics"}"""));
        _chat.Script.Enqueue(new AiChatResponse("Created Physics.", [], "fake-model"));

        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "add physics subject"));

        Assert.Null(thread.Pending);
        Assert.Single(_db.Context.Set<Subject>().Where(s => s.Name == "Physics").ToList());
    }

    [Fact]
    public async Task FailedTool_FeedsErrorBackToModel_AndLoopContinues()
    {
        _chat.Script.Enqueue(ToolCall("create_subject", """{"nope":true}""")); // missing name
        _chat.Script.Enqueue(new AiChatResponse("That didn't work.", [], "fake-model"));

        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "add subject"));

        var toolTurn = _chat.Requests[^1].Turns.Last(t => t.Role == AiChatRole.Tool);
        Assert.Contains(toolTurn.ToolResults!, r => r.IsError);
        Assert.Equal("That didn't work.", thread.Messages[^1].Text);
        var full = await _service.GetThreadAsync(thread.ConversationId);
        Assert.Contains(full.Messages, m => m.Actions.Any(a => a.Status == "Failed"));
    }

    [Fact]
    public async Task ForeignConversation_IsInvisible()
    {
        _chat.Script.Enqueue(new AiChatResponse("Hi.", [], "fake-model"));
        var thread = await _service.SendAsync(new SendAssistantMessageRequest(null, "hello"));

        _user.UserId = Guid.NewGuid(); // different user, same tenant
        await Assert.ThrowsAsync<TeacherOS.Application.Common.NotFoundException>(() =>
            _service.GetThreadAsync(thread.ConversationId));
    }

    public void Dispose() => _db.Dispose();
}
