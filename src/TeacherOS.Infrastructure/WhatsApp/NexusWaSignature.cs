using System.Security.Cryptography;
using System.Text;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// NexusWa webhook signature scheme: <c>X-NexusWa-Signature: sha256=&lt;hex&gt;</c> where hex is
/// HMAC-SHA256(secret, timestamp + "." + rawBody) over the request body exactly as
/// received — the body must never be deserialized and re-serialized before verifying,
/// because any whitespace or key-order change breaks the MAC. Fail-closed and
/// constant-time, mirroring <c>PaymobHmac</c>.
/// </summary>
public static class NexusWaSignature
{
    /// <summary>Reject envelopes older/newer than this; NexusWa re-signs each delivery
    /// attempt, so a stale timestamp means replay, not a slow retry.</summary>
    public const int TimestampToleranceSeconds = 300;

    private const string Prefix = "sha256=";

    public static string ComputeHex(string timestamp, string rawBody, string secret) =>
        Convert.ToHexStringLower(Compute(timestamp, rawBody, secret));

    public static bool Verify(string? signatureHeader, string? timestamp, string rawBody, string secret)
    {
        // No secret configured = the endpoint is not set up: reject everything rather
        // than accept anything.
        if (string.IsNullOrWhiteSpace(secret)) return false;
        if (string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrWhiteSpace(timestamp)) return false;
        if (!signatureHeader.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        byte[] received;
        try
        {
            received = Convert.FromHexString(signatureHeader[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var computed = Compute(timestamp, rawBody, secret);
        return received.Length == computed.Length
            && CryptographicOperations.FixedTimeEquals(received, computed);
    }

    /// <summary>True when the header timestamp (unix seconds) is within the replay window.</summary>
    public static bool IsTimestampFresh(string? timestamp, DateTime utcNow)
    {
        if (!long.TryParse(timestamp, out var unixSeconds)) return false;
        var sentUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
        return Math.Abs((utcNow - sentUtc).TotalSeconds) <= TimestampToleranceSeconds;
    }

    private static byte[] Compute(string timestamp, string rawBody, string secret) =>
        HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}"));
}
