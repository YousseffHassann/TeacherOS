using System.Text.Json;
using Microsoft.Extensions.AI;
using TeacherOS.Application.Ai;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// Adapts the assistant loop's <see cref="IAiChatProvider"/> seam onto Microsoft.Extensions.AI's
/// <see cref="IChatClient"/>, so transport, retries, streaming and telemetry are vendor-maintained
/// (Anthropic, OpenAI, and OpenAI-compatible hosts all speak <see cref="IChatClient"/>).
///
/// Tool calls are PASS-THROUGH: the model's requested calls are surfaced to AssistantService, which
/// executes them (confirmation, audit, tenancy) and feeds results back. Nothing is auto-invoked here
/// — we deliberately do NOT add the function-invoking middleware, so the loop stays in control.
/// </summary>
public sealed class ChatClientChatProvider(IChatClient client, string fallbackModel) : IAiChatProvider
{
    public async Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var (messages, options) = Translate(request);
        var response = await client.GetResponseAsync(messages, options, ct);
        return ToResponse(response.Messages, response.Text, response.ModelId);
    }

    public async Task<AiChatResponse> ChatStreamingAsync(
        AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
    {
        var (messages, options) = Translate(request);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(messages, options, ct))
        {
            updates.Add(update);
            // Stream only the human-visible text; tool-call fragments accumulate silently and are
            // reassembled below (their arguments arrive in pieces across updates).
            if (update.Text is { Length: > 0 } delta)
                await onTextDelta(delta, ct);
        }

        // Reassemble the stream into one response so tool calls surface whole, exactly like ChatAsync.
        var assembled = updates.ToChatResponse();
        return ToResponse(assembled.Messages, assembled.Text, assembled.ModelId);
    }

    private (List<ChatMessage> Messages, ChatOptions Options) Translate(AiChatRequest request)
    {
        var messages = new List<ChatMessage> { new(ChatRole.System, request.System) };
        foreach (var turn in request.Turns)
        {
            switch (turn.Role)
            {
                case AiChatRole.User:
                    messages.Add(new ChatMessage(ChatRole.User, turn.Text ?? string.Empty));
                    break;
                case AiChatRole.Assistant:
                    var assistantContent = new List<AIContent>();
                    if (!string.IsNullOrEmpty(turn.Text)) assistantContent.Add(new TextContent(turn.Text));
                    foreach (var call in turn.ToolCalls ?? [])
                        assistantContent.Add(new FunctionCallContent(call.Id, call.Name, ParseArguments(call.ArgumentsJson)));
                    messages.Add(new ChatMessage(ChatRole.Assistant, assistantContent));
                    break;
                case AiChatRole.Tool:
                    var toolContent = new List<AIContent>();
                    foreach (var result in turn.ToolResults ?? [])
                        // Result is our JSON string as-is; errors are already encoded as {"error":…}
                        // in ContentJson, matching how the loop already conveys failures to the model.
                        toolContent.Add(new FunctionResultContent(result.ToolCallId, result.ContentJson));
                    messages.Add(new ChatMessage(ChatRole.Tool, toolContent));
                    break;
            }
        }

        var options = new ChatOptions
        {
            // Per-request cap (overrides the client's construction-time default).
            MaxOutputTokens = request.MaxTokens,
            Tools = request.Tools.Count == 0
                ? null
                : request.Tools.Select(t => (AITool)new DeclarationTool(t)).ToList(),
        };
        return (messages, options);
    }

    private AiChatResponse ToResponse(IList<ChatMessage> messages, string text, string? modelId)
    {
        var toolCalls = messages
            .SelectMany(m => m.Contents)
            .OfType<FunctionCallContent>()
            .Select(c => new AiToolCall(c.CallId, c.Name, SerializeArguments(c.Arguments)))
            .ToList();
        return new AiChatResponse(
            string.IsNullOrEmpty(text) ? null : text,
            toolCalls,
            modelId ?? fallbackModel);
    }

    // Model args deserialize as JsonElement values (object?), which MEAI re-serializes faithfully.
    private static IDictionary<string, object?> ParseArguments(string? argumentsJson) =>
        string.IsNullOrWhiteSpace(argumentsJson)
            ? new Dictionary<string, object?>()
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson) ?? new Dictionary<string, object?>();

    private static string SerializeArguments(IDictionary<string, object?>? arguments) =>
        arguments is null || arguments.Count == 0 ? "{}" : JsonSerializer.Serialize(arguments);

    /// <summary>
    /// A tool DECLARATION only: carries name/description/JSON-schema to the model but is never
    /// invoked here (AssistantService runs the tools with confirmation/audit). It subclasses
    /// <see cref="AIFunction"/> because that is MEAI's "tool with a schema" shape; the throwing
    /// <see cref="InvokeCoreAsync"/> is unreachable — we never register function-invoking middleware.
    /// </summary>
    private sealed class DeclarationTool : AIFunction
    {
        private readonly AiToolDefinition _definition;
        private readonly JsonElement _schema;

        public DeclarationTool(AiToolDefinition definition)
        {
            _definition = definition;
            _schema = JsonSerializer.Deserialize<JsonElement>(definition.ParametersJsonSchema);
        }

        public override string Name => _definition.Name;
        public override string Description => _definition.Description;
        public override JsonElement JsonSchema => _schema;

        protected override ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            throw new NotSupportedException(
                "Declaration-only tool: executed by AssistantService, not by Microsoft.Extensions.AI.");
    }
}

/// <summary>Offline chat stub: explains itself and never calls tools. Streams its whole reply as
/// one delta so the UI's streaming path is exercised without a network/API key.</summary>
public sealed class StubChatProvider : IAiChatProvider
{
    private static AiChatResponse Reply() => new(
        "[Offline sample reply — configure an AI API key (Ai:ApiKey or ANTHROPIC_API_KEY / " +
        "OPENAI_API_KEY / GEMINI_API_KEY) to enable the assistant.] " +
        "I would normally help you create courses, lessons, students, exams and more from this chat.",
        [],
        StubCompletionProvider.ModelName);

    public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default) =>
        Task.FromResult(Reply());

    public async Task<AiChatResponse> ChatStreamingAsync(
        AiChatRequest request, Func<string, CancellationToken, Task> onTextDelta, CancellationToken ct = default)
    {
        var reply = Reply();
        if (reply.Text is { Length: > 0 } text) await onTextDelta(text, ct);
        return reply;
    }
}
