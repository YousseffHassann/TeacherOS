using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>Typed view of a Paymob processed-callback transaction object, plus the exact
/// canonical string the HMAC is computed over.</summary>
public sealed record PaymobTransaction(
    string Id,
    string OrderId,
    string MerchantOrderId,
    long AmountCents,
    string Currency,
    int IntegrationId,
    bool Success,
    bool Pending,
    bool IsRefunded,
    bool IsVoided,
    bool IsAuth,
    bool IsCapture,
    bool IsStandalonePayment,
    bool HasParentTransaction,
    string? SourceType,
    string? SourceSubType,
    string CanonicalPayload);

/// <summary>
/// Parses Paymob's "Transaction Processed" callback and rebuilds the HMAC canonical string.
///
/// The signature is HMAC-SHA512 over the concatenation (NO delimiter) of these 20 fields IN THIS
/// EXACT ORDER, taken from the <c>obj</c> node: amount_cents, created_at, currency, error_occured
/// (Paymob's misspelling — verbatim), has_parent_transaction, id, integration_id, is_3d_secure,
/// is_auth, is_capture, is_refunded, is_standalone_payment, is_voided, order.id, owner, pending,
/// source_data.pan, source_data.sub_type, source_data.type, success. Booleans render lowercase,
/// nulls/missing as empty string, numbers verbatim from the wire. Cross-verified across three
/// independent implementations; the tenant's sandbox is the final proof (rollout Phase B).
/// </summary>
public static class PaymobCallback
{
    private static readonly string[] SignedFieldPath =
    [
        "amount_cents", "created_at", "currency", "error_occured", "has_parent_transaction",
        "id", "integration_id", "is_3d_secure", "is_auth", "is_capture", "is_refunded",
        "is_standalone_payment", "is_voided", "order.id", "owner", "pending",
        "source_data.pan", "source_data.sub_type", "source_data.type", "success"
    ];

    /// <summary>Cheap pre-trust read of the merchant reference used to locate the intent+tenant
    /// BEFORE the signature is verified. Returns null if absent/unparseable.</summary>
    public static string? ReadMerchantOrderId(string rawBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (!doc.RootElement.TryGetProperty("obj", out var obj)) return null;
            if (!obj.TryGetProperty("order", out var order)) return null;
            return order.TryGetProperty("merchant_order_id", out var mid) ? ScalarText(mid) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool TryParse(string rawBody, out PaymobTransaction transaction)
    {
        transaction = null!;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(rawBody); }
        catch (JsonException) { return false; }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("obj", out var obj) || obj.ValueKind != JsonValueKind.Object)
                return false;

            var canonical = new StringBuilder();
            foreach (var path in SignedFieldPath)
                canonical.Append(ScalarText(Resolve(obj, path)));

            transaction = new PaymobTransaction(
                Id: ScalarText(Resolve(obj, "id")),
                OrderId: ScalarText(Resolve(obj, "order.id")),
                MerchantOrderId: ScalarText(Resolve(obj, "order.merchant_order_id")),
                AmountCents: GetLong(Resolve(obj, "amount_cents")),
                Currency: ScalarText(Resolve(obj, "currency")),
                IntegrationId: (int)GetLong(Resolve(obj, "integration_id")),
                Success: GetBool(Resolve(obj, "success")),
                Pending: GetBool(Resolve(obj, "pending")),
                IsRefunded: GetBool(Resolve(obj, "is_refunded")),
                IsVoided: GetBool(Resolve(obj, "is_voided")),
                IsAuth: GetBool(Resolve(obj, "is_auth")),
                IsCapture: GetBool(Resolve(obj, "is_capture")),
                IsStandalonePayment: GetBool(Resolve(obj, "is_standalone_payment")),
                HasParentTransaction: GetBool(Resolve(obj, "has_parent_transaction")),
                SourceType: NullIfEmpty(ScalarText(Resolve(obj, "source_data.type"))),
                SourceSubType: NullIfEmpty(ScalarText(Resolve(obj, "source_data.sub_type"))),
                CanonicalPayload: canonical.ToString());
            return true;
        }
    }

    // --- helpers ---

    /// <summary>Resolves a dotted path (e.g. "order.id", "source_data.pan") to a JsonElement, or a
    /// sentinel "missing" element when any segment is absent.</summary>
    private static JsonElement Resolve(JsonElement root, string path)
    {
        var current = root;
        foreach (var segment in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out var next))
                return default; // ValueKind == Undefined
            current = next;
        }
        return current;
    }

    /// <summary>Canonical scalar text used for the HMAC: strings unquoted, booleans lowercase,
    /// numbers verbatim, null/missing as empty string.</summary>
    private static string ScalarText(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => string.Empty,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.String => el.GetString() ?? string.Empty,
        JsonValueKind.Number => el.GetRawText(),
        _ => el.GetRawText()
    };

    private static long GetLong(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number when el.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => 0L
    };

    private static bool GetBool(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => bool.TryParse(el.GetString(), out var b) && b,
        _ => false
    };

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>HMAC-SHA512 signing/verification for Paymob callbacks. Mirrors HmacStreamTokenService:
/// keyed hash + <see cref="CryptographicOperations.FixedTimeEquals"/> to avoid timing leaks.</summary>
public static class PaymobHmac
{
    public static string ComputeHex(string canonicalPayload, string hmacSecret)
    {
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(hmacSecret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(canonicalPayload));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Constant-time verification. Returns false on any format problem (fail closed).</summary>
    public static bool Verify(string canonicalPayload, string? receivedHmacHex, string hmacSecret)
    {
        if (string.IsNullOrEmpty(receivedHmacHex)) return false;

        byte[] received;
        try { received = Convert.FromHexString(receivedHmacHex); }
        catch (FormatException) { return false; }

        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(hmacSecret));
        var computed = hmac.ComputeHash(Encoding.UTF8.GetBytes(canonicalPayload));
        return received.Length == computed.Length
            && CryptographicOperations.FixedTimeEquals(received, computed);
    }
}
