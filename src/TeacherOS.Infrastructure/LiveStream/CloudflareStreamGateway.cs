using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Security;

namespace TeacherOS.Infrastructure.LiveStream;

/// <summary>
/// Cloudflare Stream adapter for protected live lessons.
///
/// Each host broadcasts over RTMPS into a "live input" created with automatic recording and
/// signed-URL-only playback. (Stream's browser/WebRTC ingest is deliberately not used: it is
/// neither recorded nor playable over HLS, and saving the recording is the point.)
///
/// Playback URLs carry a JWT signed here with the account's Stream signing key — RS256,
/// <c>sub</c> = the live input or video id — so issuing one costs no API call and no rate
/// limit, however many students join at once.
/// </summary>
public sealed class CloudflareStreamGateway(
    IHttpClientFactory httpClientFactory,
    IOptions<CloudflareStreamOptions> options,
    IClock clock) : ILiveStreamGateway
{
    private const string ApiBase = "https://api.cloudflare.com/client/v4";
    // Cloudflare rejects tokens that expire more than a day ahead.
    private static readonly TimeSpan MaxTokenLifetime = TimeSpan.FromHours(24);
    // A broadcast that drops and reconnects within this long continues the same recording
    // instead of starting another one.
    private const int ReconnectWindowSeconds = 60;

    private readonly Lazy<RSA> _signingKey = new(() => LoadSigningKey(options.Value.SigningKeyPem));

    private CloudflareStreamOptions Options => options.Value;

    public bool IsConfigured => Options.IsComplete;

    public async Task<string> CreateInputAsync(string name, CancellationToken ct = default)
    {
        using var result = await SendAsync(HttpMethod.Post, "live_inputs",
            new { meta = new { name }, recording = RecordingSettings }, ct);
        return result.RootElement.GetProperty("uid").GetString()
            ?? throw new InvalidOperationException("Cloudflare Stream returned a live input without an id.");
    }

    public async Task<LiveIngest> GetIngestAsync(string inputId, CancellationToken ct = default)
    {
        using var result = await SendAsync(HttpMethod.Get, $"live_inputs/{inputId}", null, ct);
        var rtmps = result.RootElement.GetProperty("rtmps");
        return new LiveIngest(
            rtmps.GetProperty("url").GetString() ?? "",
            rtmps.GetProperty("streamKey").GetString() ?? "");
    }

    public async Task SetInputEnabledAsync(string inputId, bool enabled, CancellationToken ct = default)
    {
        // The update replaces the input's settings, so the name is read back and the recording
        // settings are sent again — switching an input off must never switch its recording off.
        using var current = await SendAsync(HttpMethod.Get, $"live_inputs/{inputId}", null, ct);
        var body = new Dictionary<string, object> { ["recording"] = RecordingSettings, ["enabled"] = enabled };
        if (current.RootElement.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
            body["meta"] = meta.Clone();

        using var _ = await SendAsync(HttpMethod.Put, $"live_inputs/{inputId}", body, ct);
    }

    public async Task<IReadOnlyList<LiveRecording>> ListRecordingsAsync(string inputId, CancellationToken ct = default)
    {
        using var result = await SendAsync(HttpMethod.Get, $"live_inputs/{inputId}/videos", null, ct);
        if (result.RootElement.ValueKind != JsonValueKind.Array) return [];

        var recordings = new List<LiveRecording>();
        foreach (var video in result.RootElement.EnumerateArray())
        {
            if (!video.TryGetProperty("uid", out var id) || id.GetString() is not { Length: > 0 } uid) continue;
            var state = video.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Object
                        && status.TryGetProperty("state", out var s)
                ? s.GetString()
                : null;
            var duration = video.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number
                ? d.GetDouble()
                : 0;
            var created = video.TryGetProperty("created", out var c) && c.TryGetDateTimeOffset(out var at)
                ? at.UtcDateTime
                : DateTime.MinValue;
            recordings.Add(new LiveRecording(
                uid,
                IsReady: state == "ready",
                IsLive: state == "live-inprogress",
                // A broadcast still on air reports a negative duration.
                DurationSeconds: Math.Max(0, duration),
                CreatedUtc: created));
        }
        return recordings;
    }

    public async Task ProtectVideoAsync(string videoId, CancellationToken ct = default)
    {
        using var _ = await SendAsync(HttpMethod.Post, videoId, new { requireSignedURLs = true }, ct);
    }

    public async Task DeleteVideoAsync(string videoId, CancellationToken ct = default)
    {
        using var _ = await SendAsync(HttpMethod.Delete, videoId, null, ct, allowNotFound: true);
    }

    public string CreatePlaybackUrl(string inputOrVideoId, TimeSpan lifetime)
    {
        EnsureConfigured();
        if (lifetime > MaxTokenLifetime) lifetime = MaxTokenLifetime;

        var keyId = Options.SigningKeyId.Trim();
        var header = JsonSerializer.Serialize(new { alg = "RS256", kid = keyId });
        var payload = JsonSerializer.Serialize(new
        {
            sub = inputOrVideoId,
            kid = keyId,
            exp = new DateTimeOffset(clock.UtcNow.Add(lifetime)).ToUnixTimeSeconds()
        });
        var signingInput = $"{Base64Url.EncodeString(header)}.{Base64Url.EncodeString(payload)}";
        var signature = _signingKey.Value.SignData(
            Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        return $"https://{PlaybackHost}/{signingInput}.{Base64Url.Encode(signature)}/manifest/video.m3u8";
    }

    private static object RecordingSettings => new
    {
        mode = "automatic",
        requireSignedURLs = true,
        timeoutSeconds = ReconnectWindowSeconds
    };

    private string PlaybackHost
    {
        get
        {
            var code = Options.CustomerCode.Trim();
            return code.Contains('.') ? code : $"customer-{code}.cloudflarestream.com";
        }
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Cloudflare Stream is not configured (LiveStream:Cloudflare).");
    }

    /// <summary>Calls the Stream API and returns the envelope's <c>result</c>.</summary>
    private async Task<JsonDocument> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct, bool allowNotFound = false)
    {
        EnsureConfigured();
        var http = httpClientFactory.CreateClient(nameof(CloudflareStreamGateway));
        using var request = new HttpRequestMessage(method, $"{ApiBase}/accounts/{Options.AccountId.Trim()}/stream/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiToken.Trim());
        if (body is not null) request.Content = JsonContent.Create(body);

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (allowNotFound && response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return JsonDocument.Parse("null");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Cloudflare Stream {method} {path} failed ({(int)response.StatusCode}): {Truncate(text)}");

        // DELETE answers with an empty body.
        if (string.IsNullOrWhiteSpace(text)) return JsonDocument.Parse("null");
        using var envelope = JsonDocument.Parse(text);
        return envelope.RootElement.TryGetProperty("result", out var result)
            ? JsonDocument.Parse(result.GetRawText())
            : JsonDocument.Parse("null");
    }

    private static string Truncate(string text) => text.Length <= 300 ? text : text[..300];

    private static RSA LoadSigningKey(string configured)
    {
        try
        {
            var pem = configured.Trim();
            if (!pem.StartsWith("-----", StringComparison.Ordinal))
                pem = Encoding.UTF8.GetString(Convert.FromBase64String(pem));

            var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            return rsa;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or CryptographicException)
        {
            throw new InvalidOperationException(
                "LiveStream:Cloudflare:SigningKeyPem is not a usable RSA private key. Paste the signing key's \"pem\" value exactly as the Stream API returned it.", ex);
        }
    }
}
