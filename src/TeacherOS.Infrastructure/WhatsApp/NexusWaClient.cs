using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>Outcome of one NexusWa send: accepted (202 "Queued" — accepted, not delivered),
/// or a typed refusal. <see cref="ErrorCode"/> carries NexusWa's machine code
/// ("contacts.opted_out", "quota.exceeded", …) so the sender can react per code instead of
/// treating every failure alike.</summary>
public sealed record NexusWaSendResult(bool Accepted, int StatusCode, string? ErrorCode, TimeSpan? RetryAfter)
{
    public static readonly NexusWaSendResult NotConfigured = new(false, 0, "not_configured", null);
}

/// <summary>
/// Raw NexusWa API client (multi-tenant WhatsApp automation; TeacherOS authenticates as
/// one tenant with <c>X-Api-Key</c>, each center is one instance). Every POST carries an
/// <c>Idempotency-Key</c> so a retried request replays the original response instead of
/// acting twice. Best-effort like the other gateways: failures are logged and reported,
/// never thrown.
///
/// Contract: docs/integration-guide.md in the nexus-wa repo.
/// </summary>
public sealed class NexusWaClient(
    IHttpClientFactory httpClientFactory,
    IOptions<NexusWaOptions> options,
    ILogger<NexusWaClient> logger) : INexusWaGateway
{
    /// <summary>The one transient refusal worth waiting out inline; anything longer and the
    /// paced dispatchers are better off dropping the message and logging.</summary>
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.BaseUrl)
        && !string.IsNullOrWhiteSpace(options.Value.ApiKey);

    public async Task<NexusWaSendResult> SendTextAsync(
        string instanceId, string toE164, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) return NexusWaSendResult.NotConfigured;

        // 429 is the only refusal that is safe to retry, and only with the SAME
        // idempotency key: NexusWa then replays the original outcome, so a timeout
        // between the two attempts cannot double-send.
        var client = Client();
        var idempotencyKey = Guid.NewGuid().ToString();
        var result = await SendTextOnceAsync(client, instanceId, toE164, text, idempotencyKey, ct);
        if (result is { StatusCode: 429, RetryAfter: { } wait } && wait <= MaxRetryAfter)
        {
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, ct);
            result = await SendTextOnceAsync(client, instanceId, toE164, text, idempotencyKey, ct);
        }
        return result;
    }

    private async Task<NexusWaSendResult> SendTextOnceAsync(
        HttpClient client, string instanceId, string toE164, string text, string idempotencyKey,
        CancellationToken ct)
    {
        try
        {
            using var request = Request(HttpMethod.Post, "v1/messages/text", idempotencyKey);
            request.Content = JsonContent.Create(new { instanceId, to = toE164, text });

            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return new(true, (int)response.StatusCode, null, null);

            var body = await response.Content.ReadAsStringAsync(ct);
            var code = ErrorCode(body);
            logger.LogWarning("NexusWa send via instance {Instance} returned {Status} ({Code})",
                instanceId, (int)response.StatusCode, code ?? "no code");
            return new(false, (int)response.StatusCode, code, RetryAfterOf(response));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "NexusWa send via instance {Instance} failed", instanceId);
            return new(false, 0, null, null);
        }
    }

    /// <summary>Returns the id of a usable instance for this center, creating one when
    /// needed. Names are unique per NexusWa tenant and an unlink deletes its instance only
    /// best-effort (NexusWa can refuse to delete one that has conversations), so a plain
    /// create after an unlink can still answer <c>instances.name_taken</c>. The existing instance is
    /// adopted when the engine can still start it; when it cannot (NexusWa's logout leaves
    /// the engine-side session gone and its start never re-creates it — a dead row), a fresh
    /// instance is created under a suffixed name instead, so the teacher still gets a QR.</summary>
    public async Task<string?> CreateInstanceAsync(string name, CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        try
        {
            var client = Client();
            var created = await CreateOnceAsync(client, name, ct);
            if (created.Id is not null) return created.Id;
            if (created.Code != "instances.name_taken") return null;

            var existing = await FindInstanceIdByNameAsync(client, name, ct);
            if (existing is not null && await StartCoreAsync(client, existing, ct))
            {
                logger.LogInformation(
                    "NexusWa instance named {Name} already exists and starts; adopting {Instance}",
                    name, existing);
                return existing;
            }

            var fallback = SuffixedName(name);
            logger.LogWarning(
                "NexusWa instance named {Name} exists but cannot be started ({Instance}); creating {Fallback} instead",
                name, existing ?? "not found", fallback);
            return (await CreateOnceAsync(client, fallback, ct)).Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "NexusWa instance create ({Name}) failed", name);
            return null;
        }
    }

    /// <summary>The slug plus a UTC minute stamp — unique enough for one center's re-links,
    /// readable on the NexusWa dashboard, and inside NexusWa's 60-character name cap.</summary>
    public static string SuffixedName(string name, DateTime? nowUtc = null)
    {
        // Invariant on purpose: on an Arabic-locale host the default calendar is Hijri.
        var stamp = (nowUtc ?? DateTime.UtcNow).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var head = name.Trim();
        const int cap = 60;
        if (head.Length + 1 + stamp.Length > cap) head = head[..(cap - 1 - stamp.Length)];
        return $"{head}-{stamp}";
    }

    private async Task<(string? Id, string? Code)> CreateOnceAsync(HttpClient client, string name, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, "v1/instances", Guid.NewGuid().ToString());
        request.Content = JsonContent.Create(new { name });

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            var code = ErrorCode(body);
            logger.LogWarning("NexusWa instance create ({Name}) returned {Status} ({Code})",
                name, (int)response.StatusCode, code ?? "no code");
            return (null, code);
        }

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var id = payload.TryGetProperty("id", out var i) ? i.GetString() : null;
        if (string.IsNullOrWhiteSpace(id))
        {
            logger.LogWarning("NexusWa instance create ({Name}) returned no id", name);
            return (null, null);
        }
        return (id, null);
    }

    private async Task<string?> FindInstanceIdByNameAsync(HttpClient client, string name, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, "v1/instances");
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("NexusWa instance list returned {Status} while resolving {Name}",
                (int)response.StatusCode, name);
            return null;
        }

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var items = payload.ValueKind == JsonValueKind.Array ? payload
            : payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("items", out var inner)
                ? inner : default;
        if (items.ValueKind != JsonValueKind.Array) return null;

        foreach (var item in items.EnumerateArray())
            if (item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                && string.Equals(n.GetString()?.Trim(), name.Trim(), StringComparison.Ordinal)
                && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(id.GetString()))
                return id.GetString();
        return null;
    }

    public Task<bool> StartInstanceAsync(string instanceId, CancellationToken ct = default) =>
        IsConfigured ? StartCoreAsync(Client(), instanceId, ct) : Task.FromResult(false);

    private async Task<bool> StartCoreAsync(HttpClient client, string instanceId, CancellationToken ct)
    {
        try
        {
            using var request = Request(
                HttpMethod.Post, $"v1/instances/{Uri.EscapeDataString(instanceId)}/start",
                Guid.NewGuid().ToString());
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                logger.LogInformation("NexusWa instance {Instance} would not start ({Status})",
                    instanceId, (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "NexusWa instance {Instance} start failed", instanceId);
            return false;
        }
    }

    public async Task<WhatsAppInstanceState> GetInstanceStateAsync(
        string instanceId, CancellationToken ct = default)
    {
        if (!IsConfigured) return new WhatsAppInstanceState("notConfigured", null, null);
        try
        {
            var client = Client();
            using var request = Request(
                HttpMethod.Get, $"v1/instances/{Uri.EscapeDataString(instanceId)}/status");
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("NexusWa state check for instance {Instance} returned {Status}",
                    instanceId, (int)response.StatusCode);
                return new WhatsAppInstanceState(
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? "unauthorized" : "error",
                    null, null);
            }

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var status = payload.TryGetProperty("status", out var s) ? s.GetString() : null;
            var state = MapState(status);

            if (state == "authorized")
                return new WhatsAppInstanceState(state, null, PhoneOf(payload));

            // Terminal/unknown states surface verbatim in Account settings, like WaPilot's.
            if (state != "notAuthorized")
                return new WhatsAppInstanceState(state, null, null);

            // Unlinked: nudge a dormant session awake, then fetch the CURRENT QR. NexusWa
            // rotates QRs every 30-60 s, so each poll refetches rather than caching —
            // rendering a stale QR makes linking fail silently. A start the engine refuses
            // (typically a logged-out instance whose engine session is gone for good) is
            // surfaced as its own state: the screen then shows a warning with Unlink instead
            // of a "loading" QR that never comes, and Unlink + Connect provisions afresh.
            if (RequiresStart(status) && !await StartCoreAsync(client, instanceId, ct))
                return new WhatsAppInstanceState("unavailable", null, null);
            return new WhatsAppInstanceState(state, await FetchQrAsync(client, instanceId, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "NexusWa state check failed for instance {Instance}", instanceId);
            return new WhatsAppInstanceState("error", null, null);
        }
    }

    public async Task<bool> LogoutInstanceAsync(string instanceId, CancellationToken ct = default)
    {
        if (!IsConfigured) return false;
        try
        {
            using var request = Request(
                HttpMethod.Post, $"v1/instances/{Uri.EscapeDataString(instanceId)}/logout",
                Guid.NewGuid().ToString());
            using var response = await Client().SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("NexusWa instance {Instance} logout returned {Status}",
                    instanceId, (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "NexusWa instance {Instance} logout failed", instanceId);
            return false;
        }
    }

    public async Task<bool> DeleteInstanceAsync(string instanceId, CancellationToken ct = default)
    {
        if (!IsConfigured) return false;
        try
        {
            using var request = Request(
                HttpMethod.Delete, $"v1/instances/{Uri.EscapeDataString(instanceId)}",
                Guid.NewGuid().ToString());
            using var response = await Client().SendAsync(request, ct);
            // Already gone is the outcome an unlink wanted: nothing left to clean up.
            if (response.StatusCode == HttpStatusCode.NotFound) return true;
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("NexusWa instance {Instance} delete returned {Status}",
                    instanceId, (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "NexusWa instance {Instance} delete failed", instanceId);
            return false;
        }
    }

    /// <summary>NexusWa's instance states, mapped onto the vocabulary Account settings
    /// renders. Anything smelling of a pairing phase shows the QR flow; unrecognized
    /// states pass through verbatim so the operator sees what NexusWa said.
    /// "Connecting" is the ~30 s the session spends booting right after a start, before
    /// "QrPending": it must stay inside the QR flow (QR shows as loading, the screen keeps
    /// polling) rather than pass through, or the teacher lands on a "state: connecting"
    /// warning that only a manual refresh gets them out of.</summary>
    public static string MapState(string? status) => (status ?? "").Trim().ToUpperInvariant() switch
    {
        "CONNECTED" => "authorized",
        "CREATED" or "CONNECTING" or "STARTING" or "STARTED" or "STOPPED" or "DISCONNECTED"
            or "LOGGEDOUT" => "notAuthorized",
        "" => "unknown",
        var other => other.Contains("QR", StringComparison.Ordinal)
            ? "notAuthorized" : other.ToLowerInvariant(),
    };

    /// <summary>States where the session is not running, so no QR can exist until a start.</summary>
    public static bool RequiresStart(string? status) => (status ?? "").Trim().ToUpperInvariant()
        is "CREATED" or "STOPPED" or "DISCONNECTED" or "LOGGEDOUT";

    /// <summary>NexusWa returns a full data: URI; the settings screen prepends its own prefix.</summary>
    public static string? StripDataUri(string? qr)
    {
        if (string.IsNullOrWhiteSpace(qr)) return null;
        var marker = qr.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
        return marker < 0 ? qr : qr[(marker + "base64,".Length)..];
    }

    /// <summary>The machine error code from a NexusWa error body, at the root or nested
    /// under "error". Null when the body is not JSON or carries none.</summary>
    public static string? ErrorCode(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (json.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String) return code.GetString();
            if (json.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("code", out var nested)
                && nested.ValueKind == JsonValueKind.String) return nested.GetString();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? PhoneOf(JsonElement payload)
    {
        foreach (var field in (string[])["phone", "phoneNumber", "msisdn"])
            if (payload.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
                && value.GetString() is { } raw && !string.IsNullOrWhiteSpace(raw))
            {
                var digits = new string(raw.TrimStart('+').TakeWhile(char.IsAsciiDigit).ToArray());
                if (digits.Length > 0) return digits;
            }
        return null;
    }

    private static TimeSpan? RetryAfterOf(HttpResponseMessage response) =>
        response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - DateTimeOffset.UtcNow,
            _ => null,
        };

    private async Task<string?> FetchQrAsync(HttpClient client, string instanceId, CancellationToken ct)
    {
        try
        {
            using var request = Request(
                HttpMethod.Get, $"v1/instances/{Uri.EscapeDataString(instanceId)}/qr");
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                // A session that is still starting has no QR yet; the screen keeps polling.
                logger.LogInformation("NexusWa QR for instance {Instance} unavailable ({Status})",
                    instanceId, (int)response.StatusCode);
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return payload.TryGetProperty("qrBase64", out var qr) ? StripDataUri(qr.GetString()) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "NexusWa QR fetch failed for instance {Instance}", instanceId);
            return null;
        }
    }

    private HttpClient Client()
    {
        var client = httpClientFactory.CreateClient(nameof(NexusWaClient));
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, $"{options.Value.BaseUrl.TrimEnd('/')}/{path}");
        request.Headers.TryAddWithoutValidation("X-Api-Key", options.Value.ApiKey);
        if (idempotencyKey is not null)
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        return request;
    }
}
