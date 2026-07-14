using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.WhatsApp;

public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    /// <summary>Green-API instance id; empty = WhatsApp channel disabled.</summary>
    public string IdInstance { get; set; } = "";
    public string ApiToken { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.green-api.com";
}

/// <summary>
/// WhatsApp via a Green-API linked-number instance (the teacher scans a QR once on
/// the Green-API console; messages then go out from that number). Best-effort by
/// design: failures are logged and reported as false, never thrown.
/// </summary>
public sealed class GreenApiWhatsAppSender(
    IOptions<WhatsAppOptions> options,
    ILogger<GreenApiWhatsAppSender> logger) : IWhatsAppSender
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.IdInstance)
        && !string.IsNullOrWhiteSpace(options.Value.ApiToken);

    public async Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) return false;
        var o = options.Value;
        try
        {
            var url = $"{o.BaseUrl.TrimEnd('/')}/waInstance{o.IdInstance}/sendMessage/{o.ApiToken}";
            var response = await Http.PostAsJsonAsync(url,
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
}
