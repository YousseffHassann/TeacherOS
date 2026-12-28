using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Kashier adapter: payment sessions (hosted card/wallet page), Basata kiosk codes (Direct API) and
/// the order lookup used for reconciliation. In <see cref="PaymentGatewayCredentials"/>,
/// <c>PublicKey</c> is the merchant id, <c>SecretKey</c> the Authorization key and <c>HmacSecret</c>
/// the Payment API Key. Contract: https://developers.kashier.io.
/// </summary>
public sealed class KashierPaymentGateway(
    HttpClient httpClient,
    IOptions<KashierOptions> options,
    IClock clock,
    ILogger<KashierPaymentGateway> logger) : IKashierGateway
{
    private readonly KashierOptions _options = options.Value;

    public async Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(
        CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
    {
        var body = new
        {
            merchantId = credentials.PublicKey,
            order = request.SpecialReference,
            amount = FormatAmount(request.AmountCents),
            currency = request.CurrencyCode,
            paymentType = "credit",
            type = "one-time",
            allowedMethods = string.Join(',', (request.AllowedMethods ?? []).Select(MethodName)),
            expireAt = (request.ExpiresAtUtc ?? clock.UtcNow.AddHours(1))
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            maxFailureAttempts = 3,
            // Stay on Kashier's page after a declined card so the payer can try another one.
            failureRedirect = false,
            display = ValidationMessages.IsArabic ? "ar" : "en",
            description = Truncate(request.ItemName, 119),
            merchantRedirect = request.RedirectionUrl,
            serverWebhook = request.NotificationUrl,
            interactionSource = "ECOMMERCE",
            enable3DS = true,
            customer = new
            {
                email = request.Billing.Email,
                reference = request.Extras?.GetValueOrDefault("studentId") ?? request.SpecialReference
            }
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase(credentials)}/v3/payment/sessions")
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.TryAddWithoutValidation("Authorization", credentials.SecretKey); // raw key, no "Bearer"
        message.Headers.TryAddWithoutValidation("api-key", credentials.HmacSecret);

        var root = await SendAsync(message, "payment session", ct);
        var sessionUrl = KashierCallback.Text(root, "sessionUrl");
        // The payer's browser is sent wherever this says, so it must at least be an https page.
        if (!Uri.TryCreate(sessionUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new PaymentGatewayException("The payment gateway did not return a checkout page.");

        // Kashier assigns its order id only once the payer attempts to pay, so there is none to bind
        // yet. Our own reference is inside Kashier's signed fields, which binds the webhook instead.
        return new CreatePaymentIntentResult(
            sessionUrl, KashierCallback.Text(root, "clientSecret"), KashierCallback.Text(root, "sessionId"),
            GatewayOrderId: null);
    }

    public async Task<KioskCodeResult> CreateKioskCodeAsync(
        CreateKioskCodeRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
    {
        // The hash covers the amount as text and Kashier recomputes it from the JSON number, so both
        // must read the same: 100, not 100.00.
        var amount = FormatAmount(request.AmountCents);
        var body = new
        {
            apiOperation = "GENERATE_CODE",
            paymentMethod = new { type = "BASATA", basata = new { mobileNumber = request.MobileNumber } },
            order = new
            {
                reference = request.SpecialReference,
                amount = decimal.Parse(amount, CultureInfo.InvariantCulture),
                currency = request.CurrencyCode
            },
            interactionSource = "ECOMMERCE",
            reconciliation = new { webhookUrl = request.NotificationUrl, merchantRedirect = request.RedirectionUrl },
            merchantId = credentials.PublicKey
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, $"{OrdersBase(credentials)}/v3/orders")
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.TryAddWithoutValidation("Kashier-Hash", KashierSignature.OrderHash(
            credentials.PublicKey, request.SpecialReference, amount, request.CurrencyCode, credentials.HmacSecret));

        var root = await SendAsync(message, "kiosk code", ct);
        var response = Child(root, "response");
        var basata = Child(Child(response, "paymentMethod"), "basata");
        var code = KashierCallback.Text(basata, "referenceCode");
        if (code.Length is 0 or > 50 || !KashierCallback.Text(root, "status").Equals("SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Kashier returned no kiosk code: {Message}", MessageOf(root));
            throw new PaymentGatewayException(ValidationMessages.L(
                "The payment gateway did not issue a kiosk code. Try again or choose another payment method.",
                "لم تصدر بوابة الدفع كودًا للمنفذ. حاول مرة أخرى أو اختر وسيلة دفع أخرى."));
        }

        // An expiry already in the past (Kashier's own example has one) says nothing usable.
        var expiresAt = DateTime.TryParse(KashierCallback.Text(basata, "expireAt"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) && parsed > clock.UtcNow
            ? parsed
            : (DateTime?)null;
        var orderId = KashierCallback.Text(Child(response, "order"), "systemOrderId");
        return new KioskCodeResult(code, expiresAt, orderId.Length == 0 ? null : orderId);
    }

    public async Task<GatewayCallbackResult?> FindCompletedPaymentAsync(
        string specialReference, PaymentGatewayCredentials credentials, CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get,
            $"{ApiBase(credentials)}/v3/payment/orders?search={Uri.EscapeDataString(specialReference)}");
        message.Headers.TryAddWithoutValidation("Authorization", credentials.SecretKey);

        var root = await SendAsync(message, "order lookup", ct);
        return KashierCallback.FindCompletedPayment(root.GetRawText(), specialReference);
    }

    public string? ReadCallbackReference(string rawBody) => KashierCallback.ReadMerchantOrderId(rawBody);

    public GatewayCallbackResult? VerifyAndParseCallback(
        string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials) =>
        KashierCallback.VerifyAndParse(rawBody, receivedHmac, credentials.HmacSecret);

    /// <summary>Refunds are made in the Kashier dashboard, as with Paymob; the resulting webhook is handled.</summary>
    public Task<RefundResult> RefundAsync(
        RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default) =>
        Task.FromResult(new RefundResult(false, null, "Refunds are not enabled for this account."));

    // --- helpers ---

    private async Task<JsonElement> SendAsync(HttpRequestMessage message, string what, CancellationToken ct)
    {
        int status;
        string content;
        try
        {
            using var response = await httpClient.SendAsync(message, ct);
            status = (int)response.StatusCode;
            content = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Kashier {What} request did not complete", what);
            throw new PaymentGatewayException(ValidationMessages.L(
                "Could not reach the payment gateway. Please try again.",
                "تعذّر الوصول إلى بوابة الدفع. حاول مرة أخرى."));
        }

        JsonElement root = default;
        try
        {
            using var doc = JsonDocument.Parse(content);
            root = doc.RootElement.Clone();
        }
        catch (JsonException) { /* an HTML error page — reported by status below */ }

        if (status is < 200 or > 299 || root.ValueKind != JsonValueKind.Object)
        {
            // Kashier's own reason (wrong key, IP not allowed, method not enabled) is for the
            // center to act on, not the payer. The body itself can carry payer data: never logged.
            logger.LogWarning("Kashier {What} request rejected ({Status}): {Message}", what, status, MessageOf(root));
            throw new PaymentGatewayException(ValidationMessages.L(
                $"The payment gateway rejected the request ({status}).",
                $"رفضت بوابة الدفع الطلب ({status})."));
        }
        return root;
    }

    /// <summary>The short human reason in an error envelope, wherever Kashier put it.</summary>
    private static string MessageOf(JsonElement root)
    {
        foreach (var candidate in new[]
        {
            KashierCallback.Text(Child(root, "messages"), "en"),
            KashierCallback.Text(Child(root, "error"), "explanation"),
            KashierCallback.Text(root, "message")
        })
            if (candidate.Length > 0) return Truncate(candidate, 200);
        return "(no message)";
    }

    private static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var child) ? child : default;

    private string ApiBase(PaymentGatewayCredentials c) =>
        (c.Environment == PaymentEnvironment.Live ? _options.LiveApiBaseUrl : _options.TestApiBaseUrl).TrimEnd('/');

    private string OrdersBase(PaymentGatewayCredentials c) =>
        (c.Environment == PaymentEnvironment.Live ? _options.LiveOrdersBaseUrl : _options.TestOrdersBaseUrl).TrimEnd('/');

    private static string FormatAmount(long cents) => (cents / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    private static string MethodName(OnlinePaymentMethod method) => method switch
    {
        OnlinePaymentMethod.Card => "card",
        OnlinePaymentMethod.Wallet => "wallet",
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Not a Kashier hosted-page method.")
    };

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
