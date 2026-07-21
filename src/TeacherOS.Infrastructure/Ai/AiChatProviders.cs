using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// Claude with tool calling via the Messages REST API. Raw HTTP (not the SDK) so the
/// tools wire format is fully under our control, mirroring the other REST providers.
/// </summary>
public sealed class AnthropicChatProvider(IOptions<AiOptions> options) : IAiChatProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public async Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var messages = new List<object>();
        foreach (var turn in request.Turns)
        {
            switch (turn.Role)
            {
                case AiChatRole.User:
                    messages.Add(new { role = "user", content = turn.Text ?? string.Empty });
                    break;
                case AiChatRole.Assistant:
                    var blocks = new List<object>();
                    if (!string.IsNullOrEmpty(turn.Text))
                        blocks.Add(new { type = "text", text = turn.Text });
                    foreach (var call in turn.ToolCalls ?? [])
                        blocks.Add(new
                        {
                            type = "tool_use",
                            id = call.Id,
                            name = call.Name,
                            input = JsonSerializer.Deserialize<JsonElement>(
                                string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson),
                        });
                    messages.Add(new { role = "assistant", content = blocks });
                    break;
                case AiChatRole.Tool:
                    messages.Add(new
                    {
                        role = "user",
                        content = (turn.ToolResults ?? []).Select(r => new
                        {
                            type = "tool_result",
                            tool_use_id = r.ToolCallId,
                            content = r.ContentJson,
                            is_error = r.IsError,
                        }).ToArray(),
                    });
                    break;
            }
        }

        var payload = new Dictionary<string, object>
        {
            ["model"] = options.Value.Model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System,
            ["messages"] = messages,
            ["tools"] = request.Tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                input_schema = JsonSerializer.Deserialize<JsonElement>(t.ParametersJsonSchema),
            }).ToArray(),
        };

        string body = "";
        for (var attempt = 1; ; attempt++)
        {
            using var http = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            http.Headers.Add("x-api-key", options.Value.ResolveApiKey());
            http.Headers.Add("anthropic-version", "2023-06-01");
            http.Content = JsonContent.Create(payload);

            using var response = await Http.SendAsync(http, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) break;

            var retryable = (int)response.StatusCode is 429 or 500 or 503 or 529;
            if (!retryable || attempt == 3)
                throw new InvalidOperationException(
                    $"Anthropic request failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");

            var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 3 * attempt;
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 30)), ct);
        }

        using var json = JsonDocument.Parse(body);
        string? text = null;
        var toolCalls = new List<AiToolCall>();
        foreach (var block in json.RootElement.GetProperty("content").EnumerateArray())
        {
            switch (block.GetProperty("type").GetString())
            {
                case "text":
                    text = (text ?? "") + block.GetProperty("text").GetString();
                    break;
                case "tool_use":
                    toolCalls.Add(new AiToolCall(
                        block.GetProperty("id").GetString()!,
                        block.GetProperty("name").GetString()!,
                        block.GetProperty("input").GetRawText()));
                    break;
            }
        }

        var modelName = json.RootElement.TryGetProperty("model", out var m) ? m.GetString() : null;
        return new AiChatResponse(text, toolCalls, modelName ?? options.Value.Model);
    }
}

/// <summary>
/// Tool calling via the OpenAI chat-completions wire format. Also serves Gemini keys
/// through Google's OpenAI-compatible endpoint, and Groq/OpenRouter via Ai:BaseUrl.
/// </summary>
public sealed class OpenAiChatProvider(IOptions<AiOptions> options, string? baseUrlOverride = null) : IAiChatProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public async Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var baseUrl = baseUrlOverride
            ?? (string.IsNullOrWhiteSpace(options.Value.BaseUrl)
                ? "https://api.openai.com/v1"
                : options.Value.BaseUrl.TrimEnd('/'));
        var isOpenAiItself = baseUrl.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);
        var isGoogle = baseUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);

        // Guard against a model name from another vendor left in config (e.g. the
        // default claude-* with only a GEMINI_API_KEY configured).
        var model = options.Value.Model;
        if (isOpenAiItself
            && (model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                || model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)))
            model = "gpt-4o-mini";
        if (isGoogle && !model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
            model = "gemini-flash-latest";

        var messages = new List<object> { new { role = "system", content = request.System } };
        foreach (var turn in request.Turns)
        {
            switch (turn.Role)
            {
                case AiChatRole.User:
                    messages.Add(new { role = "user", content = turn.Text ?? string.Empty });
                    break;
                case AiChatRole.Assistant when turn.ToolCalls is { Count: > 0 }:
                    messages.Add(new
                    {
                        role = "assistant",
                        content = string.IsNullOrEmpty(turn.Text) ? null : turn.Text,
                        tool_calls = turn.ToolCalls.Select(c => new
                        {
                            id = c.Id,
                            type = "function",
                            function = new { name = c.Name, arguments = c.ArgumentsJson },
                        }).ToArray(),
                    });
                    break;
                case AiChatRole.Assistant:
                    messages.Add(new { role = "assistant", content = turn.Text ?? string.Empty });
                    break;
                case AiChatRole.Tool:
                    foreach (var result in turn.ToolResults ?? [])
                        messages.Add(new { role = "tool", tool_call_id = result.ToolCallId, content = result.ContentJson });
                    break;
            }
        }

        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            [isOpenAiItself ? "max_completion_tokens" : "max_tokens"] =
                isOpenAiItself ? request.MaxTokens : Math.Min(request.MaxTokens, 4000),
            ["messages"] = messages,
            ["tools"] = request.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = JsonSerializer.Deserialize<JsonElement>(t.ParametersJsonSchema),
                },
            }).ToArray(),
        };

        string body = "";
        for (var attempt = 1; ; attempt++)
        {
            using var http = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
            http.Headers.Authorization = new("Bearer", options.Value.ResolveApiKey());
            http.Content = JsonContent.Create(payload);

            using var response = await Http.SendAsync(http, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) break;

            var retryable = (int)response.StatusCode is 429 or 500 or 503;
            if (!retryable || attempt == 3)
                throw new InvalidOperationException(
                    $"AI request to {baseUrl} failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");

            var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 3 * attempt;
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 30)), ct);
        }

        using var json = JsonDocument.Parse(body);
        var message = json.RootElement.GetProperty("choices")[0].GetProperty("message");
        var text = message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString()
            : null;

        var toolCalls = new List<AiToolCall>();
        if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
            foreach (var call in calls.EnumerateArray())
            {
                var fn = call.GetProperty("function");
                toolCalls.Add(new AiToolCall(
                    call.GetProperty("id").GetString()!,
                    fn.GetProperty("name").GetString()!,
                    fn.GetProperty("arguments").GetString() ?? "{}"));
            }

        var modelName = json.RootElement.TryGetProperty("model", out var m) ? m.GetString() : null;
        return new AiChatResponse(text, toolCalls, modelName ?? model);
    }
}

/// <summary>Offline chat stub: explains itself and never calls tools.</summary>
public sealed class StubChatProvider : IAiChatProvider
{
    public Task<AiChatResponse> ChatAsync(AiChatRequest request, CancellationToken ct = default) =>
        Task.FromResult(new AiChatResponse(
            "[Offline sample reply — configure an AI API key (Ai:ApiKey or ANTHROPIC_API_KEY / " +
            "OPENAI_API_KEY / GEMINI_API_KEY) to enable the assistant.] " +
            "I would normally help you create courses, lessons, students, exams and more from this chat.",
            [],
            StubCompletionProvider.ModelName));
}
