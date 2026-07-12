using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>Bot API token from @BotFather; empty = Telegram channel disabled.</summary>
    public string BotToken { get; set; } = "";
}

/// <summary>One inbound bot message, reduced to what the link flow needs.</summary>
public sealed record TelegramUpdate(long UpdateId, long ChatId, string? Text);

/// <summary>
/// Minimal Telegram Bot API client (sendMessage/getMe/getUpdates via long polling).
/// Best-effort by design: failures are logged and reported as false, never thrown —
/// a Telegram outage must not break the flows that send through it.
/// </summary>
public sealed class TelegramBotClient(
    IOptions<TelegramOptions> options,
    ILogger<TelegramBotClient> logger) : ITelegramSender
{
    // Long polling holds requests open ~25s; per-call CTS bounds each request instead.
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private string? _botUsername;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.BotToken);

    private string Api(string method) => $"https://api.telegram.org/bot{options.Value.BotToken}/{method}";

    public async Task<string?> GetBotUsernameAsync(CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        if (_botUsername is not null) return _botUsername;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            var payload = await Http.GetFromJsonAsync<JsonElement>(Api("getMe"), cts.Token);
            _botUsername = payload.GetProperty("result").GetProperty("username").GetString();
            return _botUsername;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Telegram getMe failed — check Telegram:BotToken");
            return null;
        }
    }

    public async Task<bool> SendAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            var response = await Http.PostAsJsonAsync(
                Api("sendMessage"), new { chat_id = chatId, text }, cts.Token);
            if (response.IsSuccessStatusCode) return true;

            logger.LogWarning("Telegram sendMessage to chat {ChatId} returned {Status}: {Body}",
                chatId, (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Telegram sendMessage to chat {ChatId} failed", chatId);
            return false;
        }
    }

    /// <summary>Long-polls for updates; used only by the account-link background service.</summary>
    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        long offset, int timeoutSeconds, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds + 10));
        var payload = await Http.GetFromJsonAsync<JsonElement>(
            $"{Api("getUpdates")}?offset={offset}&timeout={timeoutSeconds}&allowed_updates=[\"message\"]",
            cts.Token);

        var updates = new List<TelegramUpdate>();
        foreach (var update in payload.GetProperty("result").EnumerateArray())
        {
            long chatId = 0;
            string? text = null;
            if (update.TryGetProperty("message", out var message))
            {
                chatId = message.GetProperty("chat").GetProperty("id").GetInt64();
                text = message.TryGetProperty("text", out var t) ? t.GetString() : null;
            }
            updates.Add(new TelegramUpdate(update.GetProperty("update_id").GetInt64(), chatId, text));
        }
        return updates;
    }
}
