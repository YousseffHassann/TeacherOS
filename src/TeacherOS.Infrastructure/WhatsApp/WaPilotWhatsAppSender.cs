using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// WhatsApp via WaPilot (https://wapilot.net) linked-number instances: the center creates
/// an instance in the WaPilot dashboard, pastes its name and API token into Account
/// settings, then scans the pairing QR once — notifications then leave from its own number.
///
/// Two behaviours differ from a raw send API and are deliberate here:
/// WaPilot *queues* messages for its own worker, so a success means "accepted", not
/// "delivered"; and a stopped instance is started on demand while linking, because the
/// settings screen polls this to show the QR and a stopped session never produces one.
///
/// Best-effort like every other channel: failures are logged and reported, never thrown.
///
/// Contract: https://app.wapilot.net/docs/openapi/api-v2.yaml
/// </summary>
public sealed class WaPilotWhatsAppSender(
    IHttpClientFactory httpClientFactory,
    IOptions<WhatsAppOptions> options,
    ILogger<WaPilotWhatsAppSender> logger) : IWhatsAppSender
{
    private const string DefaultBaseUrl = "https://api.wapilot.net/api";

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
            using var request = Request(HttpMethod.Post, apiToken, $"v2/{Uri.EscapeDataString(idInstance)}/send-message");
            request.Content = JsonContent.Create(new { chat_id = $"{phoneDigits}@c.us", text });

            using var response = await Client().SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode && !SaysFailure(body)) return true;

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
            var client = Client();
            var instance = Uri.EscapeDataString(idInstance);

            using var request = Request(HttpMethod.Get, apiToken, $"v2/instances/{instance}/status");
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("WhatsApp state check for instance {Instance} returned {Status}",
                    idInstance, (int)response.StatusCode);
                return new WhatsAppInstanceState(
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? "unauthorized" : "error",
                    null, null);
            }

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var status = payload.TryGetProperty("status", out var s) ? s.GetString() : null;

            var state = MapState(status);

            if (state == "authorized")
                return new WhatsAppInstanceState(state, null,
                    PhoneFromMeId(payload.TryGetProperty("me_id", out var me) ? me.GetString() : null));

            // FAILED and anything WaPilot adds later surface verbatim in Account settings.
            if (state != "notAuthorized")
                return new WhatsAppInstanceState(state, null, null);

            // A session that was never started (or was logged out) has no QR until it runs.
            if (string.Equals(status, "STOPPED", StringComparison.OrdinalIgnoreCase))
                await StartAsync(client, instance, apiToken, ct);

            return new WhatsAppInstanceState(state, await FetchQrAsync(client, instance, apiToken, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "WhatsApp state check failed for instance {Instance}", idInstance);
            return new WhatsAppInstanceState("error", null, null);
        }
    }

    /// <summary>WaPilot's session states, mapped onto the states Account settings renders.</summary>
    public static string MapState(string? status) => (status ?? "").ToUpperInvariant() switch
    {
        "WORKING" => "authorized",
        "SCAN_QR_CODE" or "STARTING" or "STOPPED" => "notAuthorized",
        "" => "unknown",
        var other => other.ToLowerInvariant(),
    };

    /// <summary>me_id is a WhatsApp JID ("201001234567:12@c.us"); keep the number.</summary>
    public static string? PhoneFromMeId(string? meId)
    {
        if (string.IsNullOrWhiteSpace(meId)) return null;
        var digits = new string(meId.TrimStart('+').TakeWhile(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>WaPilot returns a full data: URI; the settings screen prepends its own prefix.</summary>
    public static string? StripDataUri(string? qr)
    {
        if (string.IsNullOrWhiteSpace(qr)) return null;
        var marker = qr.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
        return marker < 0 ? qr : qr[(marker + "base64,".Length)..];
    }

    /// <summary>A 200 body that still says success:false must not read as sent.</summary>
    private static bool SaysFailure(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("success", out var success)
                && success.ValueKind == JsonValueKind.False;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<string?> FetchQrAsync(
        HttpClient client, string instance, string apiToken, CancellationToken ct)
    {
        try
        {
            using var request = Request(HttpMethod.Get, apiToken, $"v2/instances/{instance}/qr-code");
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                // 409 = WaPilot wants the extra phone-side confirmation, which only its own
                // dashboard can complete; the screen keeps polling until the QR appears.
                logger.LogInformation("WhatsApp QR for instance {Instance} unavailable ({Status})",
                    instance, (int)response.StatusCode);
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return payload.TryGetProperty("qr", out var qr) ? StripDataUri(qr.GetString()) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "WhatsApp QR fetch failed for instance {Instance}", instance);
            return null;
        }
    }

    private async Task StartAsync(HttpClient client, string instance, string apiToken, CancellationToken ct)
    {
        try
        {
            using var request = Request(HttpMethod.Post, apiToken, $"v2/instances/{instance}/start");
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                logger.LogInformation("WhatsApp instance {Instance} would not start ({Status})",
                    instance, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "WhatsApp instance {Instance} start failed", instance);
        }
    }

    private HttpClient Client()
    {
        var client = httpClientFactory.CreateClient(nameof(WaPilotWhatsAppSender));
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private HttpRequestMessage Request(HttpMethod method, string apiToken, string path)
    {
        var baseUrl = string.IsNullOrWhiteSpace(options.Value.BaseUrl) ? DefaultBaseUrl : options.Value.BaseUrl;
        var request = new HttpRequestMessage(method, $"{baseUrl.TrimEnd('/')}/{path}");
        request.Headers.TryAddWithoutValidation("token", apiToken);
        return request;
    }
}
