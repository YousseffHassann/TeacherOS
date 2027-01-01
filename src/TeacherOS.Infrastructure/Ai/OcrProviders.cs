using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// OCR by asking the configured vision-capable model to transcribe a scanned image or PDF.
/// One class dispatches to the Anthropic / OpenAI / Gemini REST APIs (same key/model config as
/// text completion). PDFs are supported natively by Anthropic and Gemini; OpenAI chat handles
/// images only.
/// </summary>
public sealed class LlmVisionOcrProvider(IOptions<AiOptions> options) : IOcrProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private const int MaxTokens = 8000;

    private const string Prompt =
        "You are an OCR engine. Transcribe ALL text from the provided document exactly as it " +
        "appears, preserving question numbers, options, and layout order. Output only the " +
        "transcribed text — no commentary.";

    public Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default)
    {
        var base64 = Convert.ToBase64String(content);
        return options.Value.ResolveProvider() switch
        {
            "anthropic" => AnthropicAsync(base64, mediaType, ct),
            "gemini" => GeminiAsync(base64, mediaType, ct),
            _ => OpenAiAsync(base64, mediaType, ct),
        };
    }

    private async Task<string> AnthropicAsync(string base64, string mediaType, CancellationToken ct)
    {
        object source = new { type = "base64", media_type = mediaType, data = base64 };
        object mediaBlock = mediaType == "application/pdf"
            ? new { type = "document", source }
            : new { type = "image", source };

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        request.Headers.TryAddWithoutValidation("x-api-key", options.Value.ResolveApiKey());
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        request.Content = JsonContent.Create(new
        {
            model = VisionModel("claude-3-5-sonnet-latest", "gpt", "gemini"),
            max_tokens = MaxTokens,
            system = Prompt,
            messages = new[]
            {
                new { role = "user", content = new[] { mediaBlock, new { type = "text", text = "Transcribe this document." } } },
            },
        });

        var body = await SendAsync(request, "Anthropic", ct);
        using var json = JsonDocument.Parse(body);
        return string.Concat(json.RootElement.GetProperty("content").EnumerateArray()
            .Where(b => b.GetProperty("type").GetString() == "text")
            .Select(b => b.GetProperty("text").GetString()));
    }

    private async Task<string> OpenAiAsync(string base64, string mediaType, CancellationToken ct)
    {
        if (mediaType == "application/pdf")
            throw new NotSupportedException(
                "PDF OCR isn't available on the OpenAI provider; configure an Anthropic or Gemini key, or upload page images.");

        var baseUrl = string.IsNullOrWhiteSpace(options.Value.BaseUrl)
            ? "https://api.openai.com/v1"
            : options.Value.BaseUrl.TrimEnd('/');

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ResolveApiKey());
        request.Content = JsonContent.Create(new
        {
            model = VisionModel("gpt-4o-mini", "claude", "gemini"),
            max_completion_tokens = MaxTokens,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = Prompt },
                        new { type = "image_url", image_url = new { url = $"data:{mediaType};base64,{base64}" } },
                    },
                },
            },
        });

        var body = await SendAsync(request, "OpenAI", ct);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private async Task<string> GeminiAsync(string base64, string mediaType, CancellationToken ct)
    {
        var model = VisionModel("gemini-flash-latest", "claude", "gpt");
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={options.Value.ResolveApiKey()}";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = JsonContent.Create(new
        {
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { inline_data = new { mime_type = mediaType, data = base64 } },
                        new { text = Prompt },
                    },
                },
            },
            generationConfig = new { maxOutputTokens = MaxTokens },
        });

        var body = await SendAsync(request, "Gemini", ct);
        using var json = JsonDocument.Parse(body);
        return string.Concat(json.RootElement.GetProperty("candidates")[0].GetProperty("content")
            .GetProperty("parts").EnumerateArray()
            .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null));
    }

    /// <summary>Uses the configured model, unless it's for a different vendor (a text-only default
    /// left in config), in which case fall back to a known vision model.</summary>
    private string VisionModel(string fallback, params string[] foreignPrefixes) =>
        foreignPrefixes.Any(p => options.Value.Model.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            ? fallback
            : options.Value.Model;

    private static async Task<string> SendAsync(HttpRequestMessage request, string provider, CancellationToken ct)
    {
        using var response = await Http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"{provider} OCR request failed ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 400)]}");
        return body;
    }
}

/// <summary>Used when no vision-capable AI is configured: says plainly that scans can't be read,
/// instead of filling the bank or the knowledge base with placeholder text.</summary>
public sealed class UnavailableOcrProvider : IOcrProvider
{
    public Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default) =>
        throw new ConflictException(ValidationMessages.L(
            "This file is a photo or a scan, and reading those needs an AI key. Upload the Word file or a PDF whose text you can select instead; those are read for free.",
            "هذا الملف صورة أو نسخة ممسوحة ضوئيًا، وقراءتها تحتاج إلى مفتاح ذكاء اصطناعي. ارفع ملف Word أو ملف PDF يمكن تحديد نصه، فقراءتهما مجانية."));
}
