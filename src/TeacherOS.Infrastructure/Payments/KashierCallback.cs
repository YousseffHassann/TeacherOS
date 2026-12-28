using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Parses Kashier's webhook (<c>{ event, data }</c>) and rebuilds the string its signature covers.
///
/// Kashier names the signed fields inside the body itself (<c>data.signatureKeys</c>): sort them,
/// join as <c>key=urlEncoded(value)</c> with <c>&amp;</c>, HMAC-SHA256 with the Payment API Key. A
/// body that picks its own signed fields cannot be trusted blindly: the same key also signs the
/// browser's redirect URL, so a payer holds a genuine signature over
/// <c>paymentStatus=FAILURE&amp;…</c> and could name that whole string as one "key" while claiming
/// <c>status: SUCCESS</c>. So keys must be plain names, and every field we act on must be among them.
/// </summary>
public static class KashierCallback
{
    /// <summary>Everything the credit decision reads. An event that leaves one unsigned is refused.</summary>
    private static readonly string[] RequiredSignedFields =
        ["amount", "currency", "merchantOrderId", "status", "transactionId"];

    /// <summary>Cheap pre-trust read of our reference, used to locate the intent+tenant BEFORE the
    /// signature is verified. Returns null if absent/unparseable.</summary>
    public static string? ReadMerchantOrderId(string rawBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            return TryGetData(doc.RootElement, out var data) ? NullIfEmpty(Text(data, "merchantOrderId")) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The verified, normalized event — or null on any signature or shape problem (fail closed).</summary>
    public static GatewayCallbackResult? VerifyAndParse(string rawBody, string? receivedSignature, string paymentApiKey)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (!TryGetData(doc.RootElement, out var data)
                || CanonicalPayload(data) is not { } canonical
                || !KashierSignature.Verify(canonical, receivedSignature, paymentApiKey))
                return null;

            return Normalize(Text(doc.RootElement, "event"), data);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The signed string, or null when the body's own field list is not acceptable.</summary>
    public static string? CanonicalPayload(JsonElement data)
    {
        if (!data.TryGetProperty("signatureKeys", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;

        var keys = new List<string>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return null;
            var key = item.GetString()!;
            if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
            keys.Add(key);
        }
        if (RequiredSignedFields.Any(required => !keys.Contains(required, StringComparer.Ordinal))) return null;
        keys.Sort(StringComparer.Ordinal);

        var payload = new StringBuilder();
        foreach (var key in keys)
        {
            if (!data.TryGetProperty(key, out var value)) continue; // Kashier's own sample skips absent keys
            if (payload.Length > 0) payload.Append('&');
            payload.Append(key).Append('=').Append(Uri.EscapeDataString(Scalar(value)));
        }
        return payload.ToString();
    }

    private static GatewayCallbackResult? Normalize(string eventName, JsonElement data)
    {
        var transactionId = Text(data, "transactionId");
        if (transactionId.Length == 0 || !TryGetCents(data, "amount", out var amountCents)) return null;

        var name = eventName.ToLowerInvariant();
        var kind = name switch
        {
            "refund" => GatewayCallbackKind.Refund,
            "partial_refund" => GatewayCallbackKind.PartialRefund,
            "void" or "reversal" => GatewayCallbackKind.Void,
            _ => GatewayCallbackKind.Payment
        };
        var status = Text(data, "status").ToUpperInvariant();

        // Only these two operations move money to the center. Everything else that can report
        // SUCCESS — authorizing a card, generating a kiosk code — is a step on the way there.
        var collectsMoney = name is "pay" or "capture";
        var isReversal = kind != GatewayCallbackKind.Payment;
        var success = status == "SUCCESS" && (collectsMoney || isReversal);
        var failed = name == "reject" || status is "FAILURE" or "EXPIRED" or "CANCEL" or "REVOKED";

        return Result(kind,
            // A reversal gets its own id even if Kashier reuses the payment's: the ledger allows
            // one row per id, and a refund must never be mistaken for a repeat of its payment.
            isReversal ? $"{transactionId}:{name}" : transactionId,
            Text(data, "kashierOrderId"), Text(data, "merchantOrderId"), amountCents, Text(data, "currency"),
            success, pending: !success && !failed, NullIfEmpty(Text(data, "method")));
    }

    /// <summary>
    /// Finds the completed payment for <paramref name="reference"/> in an order-lookup response, or
    /// null. The search is a partial match on Kashier's side, so the reference is compared exactly;
    /// and the order must be CAPTURED with a successful pay/capture transaction, because a merely
    /// generated kiosk code is a "SUCCESS" transaction too.
    /// </summary>
    public static GatewayCallbackResult? FindCompletedPayment(string responseBody, string reference)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("data", out var orders) || orders.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var order in orders.EnumerateArray())
            {
                if (order.ValueKind != JsonValueKind.Object
                    || Text(order, "merchantOrderId") != reference
                    || !Text(order, "status").Equals("CAPTURED", StringComparison.OrdinalIgnoreCase)
                    || !order.TryGetProperty("transactions", out var transactions)
                    || transactions.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var tx in transactions.EnumerateArray())
                {
                    var transactionId = Text(tx, "transactionId");
                    if (Text(tx, "operation").ToLowerInvariant() is not ("pay" or "capture")
                        || !Text(tx, "status").Equals("SUCCESS", StringComparison.OrdinalIgnoreCase)
                        || transactionId.Length == 0
                        || !TryGetCents(tx, "amount", out var amountCents))
                        continue;

                    return Result(GatewayCallbackKind.Payment, transactionId, Text(order, "orderId"), reference,
                        amountCents, Text(tx, "currency"), success: true, pending: false,
                        NullIfEmpty(Text(order, "method")));
                }
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static GatewayCallbackResult Result(
        GatewayCallbackKind kind, string transactionId, string orderId, string reference, long amountCents,
        string currency, bool success, bool pending, string? method) => new(
            kind, transactionId, orderId, reference, amountCents, currency, IntegrationId: 0,
            Success: success, Pending: pending,
            IsRefunded: kind is GatewayCallbackKind.Refund or GatewayCallbackKind.PartialRefund,
            IsVoided: kind == GatewayCallbackKind.Void,
            IsAuth: false, IsCapture: false, IsStandalonePayment: true,
            SourceType: method, SourceSubType: null);

    // --- helpers ---

    private static bool TryGetData(JsonElement root, out JsonElement data)
    {
        data = default;
        return root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("data", out data) && data.ValueKind == JsonValueKind.Object;
    }

    internal static string Text(JsonElement parent, string property) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out var value) ? Scalar(value) : "";

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => "",
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => value.GetRawText()
    };

    /// <summary>Kashier sends major units (EGP), as a number or a string.</summary>
    private static bool TryGetCents(JsonElement parent, string property, out long cents)
    {
        cents = 0;
        if (!decimal.TryParse(Text(parent, property), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
            || amount is < 0 or > 1_000_000_000m)
            return false;
        cents = (long)decimal.Round(amount * 100, MidpointRounding.AwayFromZero);
        return true;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}

/// <summary>HMAC-SHA256 with the center's Payment API Key: signs our orders, verifies Kashier's webhooks.</summary>
public static class KashierSignature
{
    public static string ComputeHex(string payload, string paymentApiKey) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(paymentApiKey), Encoding.UTF8.GetBytes(payload)));

    /// <summary>The "Kashier-Hash" header of a Direct API order.</summary>
    public static string OrderHash(string merchantId, string reference, string amount, string currency, string paymentApiKey) =>
        ComputeHex($"/?payment={merchantId}.{reference}.{amount}.{currency}", paymentApiKey);

    /// <summary>Constant-time verification. Returns false on any format problem (fail closed).</summary>
    public static bool Verify(string payload, string? receivedHex, string paymentApiKey)
    {
        if (string.IsNullOrEmpty(receivedHex)) return false;
        byte[] received;
        try { received = Convert.FromHexString(receivedHex); }
        catch (FormatException) { return false; }

        var computed = HMACSHA256.HashData(Encoding.UTF8.GetBytes(paymentApiKey), Encoding.UTF8.GetBytes(payload));
        return CryptographicOperations.FixedTimeEquals(received, computed);
    }
}
