using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.WhatsApp;

public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    /// <summary>Server-level fallback instance; empty = only per-center instances send.</summary>
    public string IdInstance { get; set; } = "";
    public string ApiToken { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.green-api.com";
}

/// <summary>
/// WhatsApp via Green-API linked-number instances (a teacher scans a QR once and
/// messages go out from their own number). Best-effort by design: failures are
/// logged and reported as false, never thrown.
/// </summary>
public sealed class GreenApiWhatsAppSender(
    IOptions<WhatsAppOptions> options,
    ILogger<GreenApiWhatsAppSender> logger) : IWhatsAppSender
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.IdInstance)
        && !string.IsNullOrWhiteSpace(options.Value.ApiToken);

    public Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default) =>
        IsConfigured
            ? SendAsync(options.Value.IdInstance, options.Value.ApiToken, phoneDigits, text, ct)
            : Task.FromResult(false);

    public async Task<bool> SendAsync(
        string idInstance, string apiToken, string phoneDigits, string text, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.PostAsJsonAsync(
                Api(idInstance, apiToken, "sendMessage"),
                new { chatId = $"{phoneDigits}@c.us", message = text }, ct);
            if (response.IsSuccessStatusCode) return true;

            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("WhatsApp send to {Phone} returned {Status}: {Body}",
                phoneDigits, (int)response.StatusCode, body[..Math.Min(body.Length, 200)]);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "WhatsApp send to {Phone} failed", phoneDigits);
            return false;
        }
    }

    public async Task<WhatsAppInstanceState> GetInstanceStateAsync(
        string idInstance, string apiToken, CancellationToken ct = default)
    {
        try
        {
            var state = await Http.GetFromJsonAsync<JsonElement>(
                Api(idInstance, apiToken, "getStateInstance"), ct);
            var stateName = state.GetProperty("stateInstance").GetString() ?? "unknown";

            switch (stateName)
            {
                case "authorized":
                {
                    string? phone = null;
                    try
                    {
                        var settings = await Http.GetFromJsonAsync<JsonElement>(
                            Api(idInstance, apiToken, "getWaSettings"), ct);
                        phone = settings.TryGetProperty("phone", out var p) ? p.GetString() : null;
                    }
                    catch { /* phone is decorative */ }
                    return new WhatsAppInstanceState("authorized", null, phone);
                }
                case "notAuthorized":
                {
                    // The pairing QR; Green-API rotates it every ~20 seconds.
                    string? qr = null;
                    try
                    {
                        var qrPayload = await Http.GetFromJsonAsync<JsonElement>(
                            Api(idInstance, apiToken, "qr"), ct);
                        if (qrPayload.TryGetProperty("type", out var qtype) && qtype.GetString() == "qrCode")
                            qr = qrPayload.GetProperty("message").GetString();
                    }
                    catch (Exception ex) { logger.LogWarning(ex, "WhatsApp QR fetch failed"); }
                    return new WhatsAppInstanceState("notAuthorized", qr, null);
                }
                default:
                    return new WhatsAppInstanceState(stateName, null, null);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "WhatsApp state check failed for instance {Instance}", idInstance);
            return new WhatsAppInstanceState("error", null, null);
        }
    }

    private string Api(string idInstance, string apiToken, string method) =>
        $"{options.Value.BaseUrl.TrimEnd('/')}/waInstance{idInstance}/{method}/{apiToken}";
}
