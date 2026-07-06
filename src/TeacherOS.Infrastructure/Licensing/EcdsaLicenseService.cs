using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Licensing;

public sealed class LicenseOptions
{
    public const string SectionName = "License";

    /// <summary>The product serial number issued by TeacherOS.LicenseGen (valid for 3 months).</summary>
    public string? SerialNumber { get; set; }
    /// <summary>Base64 SubjectPublicKeyInfo of the vendor's ECDSA P-256 public key.</summary>
    public string? PublicKey { get; set; }
}

/// <summary>Signed content of a serial number. Must stay in sync with TeacherOS.LicenseGen.</summary>
public sealed record LicensePayload(string Product, string Customer, DateTime IssuedUtc, DateTime ExpiresUtc);

/// <summary>
/// Validates the serial number from configuration. Serials are ECDSA-signed
/// (`TOS1.&lt;payload&gt;.&lt;signature&gt;`), so they cannot be forged or extended without the
/// vendor's private key; the app ships only the public key. Signature verification is
/// memoized per serial; the expiry window is re-checked on every call.
/// </summary>
public sealed class EcdsaLicenseService(IOptions<LicenseOptions> options, IClock clock) : ILicenseService
{
    public const string SerialPrefix = "TOS1";
    public const string ProductName = "TeacherOS";

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly LicenseOptions _options = options.Value;
    private (string Serial, LicensePayload? Payload, string? Error)? _verified;
    private readonly Lock _gate = new();

    public LicenseStatus GetStatus()
    {
        var serial = _options.SerialNumber;
        if (string.IsNullOrWhiteSpace(serial))
            return Invalid("No serial number is configured (License:SerialNumber).");

        var (payload, error) = VerifySignature(serial.Trim());
        if (payload is null)
            return Invalid(error ?? "Serial number is invalid.");

        var now = clock.UtcNow;
        if (now < payload.IssuedUtc.AddMinutes(-5))
            return Invalid("Serial number is not yet valid.", payload);
        if (now >= payload.ExpiresUtc)
            return Invalid($"Serial number expired on {payload.ExpiresUtc:yyyy-MM-dd}. Request a renewal.", payload);

        return new LicenseStatus(true, payload.Customer, payload.IssuedUtc, payload.ExpiresUtc, null);
    }

    private (LicensePayload? Payload, string? Error) VerifySignature(string serial)
    {
        lock (_gate)
        {
            if (_verified is { } cached && cached.Serial == serial)
                return (cached.Payload, cached.Error);

            var result = VerifySignatureCore(serial);
            _verified = (serial, result.Payload, result.Error);
            return result;
        }
    }

    private (LicensePayload? Payload, string? Error) VerifySignatureCore(string serial)
    {
        if (string.IsNullOrWhiteSpace(_options.PublicKey))
            return (null, "No license public key is configured (License:PublicKey).");

        var parts = serial.Split('.');
        if (parts.Length != 3 || parts[0] != SerialPrefix)
            return (null, "Serial number format is not recognized.");

        try
        {
            var payloadBytes = Base64Url.Decode(parts[1]);
            var signature = Base64Url.Decode(parts[2]);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(_options.PublicKey), out _);
            if (!ecdsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256))
                return (null, "Serial number signature is invalid.");

            var payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOptions);
            if (payload is null || payload.Product != ProductName)
                return (null, "Serial number was not issued for this product.");

            return (payload, null);
        }
        catch (FormatException)
        {
            return (null, "Serial number is malformed.");
        }
        catch (CryptographicException)
        {
            return (null, "License public key or signature is invalid.");
        }
        catch (JsonException)
        {
            return (null, "Serial number payload is malformed.");
        }
    }

    private static LicenseStatus Invalid(string reason, LicensePayload? payload = null) =>
        new(false, payload?.Customer, payload?.IssuedUtc, payload?.ExpiresUtc, reason);
}

public static class Base64Url
{
    public static string Encode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '='));
    }

    public static string EncodeString(string value) => Encode(Encoding.UTF8.GetBytes(value));
}
