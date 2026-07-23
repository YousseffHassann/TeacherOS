using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;
using TeacherOS.Application.Ai;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// Builds the raw <see cref="IChatClient"/> for the configured provider (before the logging/OTel
/// middleware is layered on in DI). Returns null when no key is configured, so the caller falls back
/// to the offline stub. Mirrors the key/model guards the old REST providers applied.
/// </summary>
internal static class AiChatClientFactory
{
    private const int DefaultMaxOutputTokens = 4096;
    private const string GeminiOpenAiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai";

    public static IChatClient? Build(AiOptions o) => o.ResolveProvider() switch
    {
        "anthropic" => new AnthropicClient { ApiKey = o.ResolveApiKey() }
            .AsIChatClient(o.Model, DefaultMaxOutputTokens),
        "gemini" => BuildOpenAiCompatible(o, GeminiOpenAiEndpoint),
        "openai" => BuildOpenAiCompatible(o, string.IsNullOrWhiteSpace(o.BaseUrl) ? null : o.BaseUrl.TrimEnd('/')),
        _ => null,
    };

    /// <summary>OpenAI itself (default endpoint), or any OpenAI-compatible host (Gemini's OpenAI
    /// endpoint, Groq/OpenRouter/Mistral via BaseUrl) addressed through a custom endpoint.</summary>
    private static IChatClient BuildOpenAiCompatible(AiOptions o, string? endpoint)
    {
        var isOpenAiItself = endpoint is null
            || endpoint.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);
        var isGoogle = endpoint?.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) == true;

        // Guard against a model name from another vendor left in config (the REST providers did the
        // same): fall back to a sane default for the host we're actually talking to. Custom hosts
        // (Groq/OpenRouter) serve their own names, so we trust the configured model there.
        var model = o.Model;
        if (isOpenAiItself && (model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                               || model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)))
            model = "gpt-4o-mini";
        if (isGoogle && !model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
            model = "gemini-flash-latest";

        var clientOptions = new OpenAIClientOptions();
        if (!isOpenAiItself && endpoint is not null) clientOptions.Endpoint = new Uri(endpoint);

        var client = new OpenAIClient(new ApiKeyCredential(o.ResolveApiKey() ?? string.Empty), clientOptions);
        return client.GetChatClient(model).AsIChatClient();
    }
}
