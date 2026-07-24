using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Payments;

namespace TeacherOS.Infrastructure.Payments;

/// <summary>
/// Paymob adapter for <see cref="IPaymentGateway"/> built on the Unified Intention API. Every call
/// takes the tenant's own <see cref="PaymentGatewayCredentials"/> (never global config), so funds
/// settle to that center's account. Unlike the best-effort messaging adapters, HTTP failures throw
/// <see cref="PaymentGatewayException"/> so a payer is never shown a silent success.
/// </summary>
public sealed class PaymobPaymentGateway(HttpClient httpClient, IOptions<PaymobOptions> options)
    : IPaymentGateway
{
    private readonly PaymobOptions _options = options.Value;

    public async Task<CreatePaymentIntentResult> CreatePaymentIntentAsync(
        CreatePaymentIntentRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
    {
        var body = new
        {
            amount = request.AmountCents,
            currency = request.CurrencyCode,
            payment_methods = request.PaymentMethodIntegrationIds,
            items = new[]
            {
                new { name = Truncate(request.ItemName, 50), amount = request.AmountCents, quantity = 1 }
            },
            billing_data = new
            {
                first_name = request.Billing.FirstName,
                last_name = request.Billing.LastName,
                email = request.Billing.Email,
                phone_number = request.Billing.PhoneNumber
            },
            special_reference = request.SpecialReference,
            notification_url = request.NotificationUrl,
            redirection_url = request.RedirectionUrl,
            extras = request.Extras
        };

        // Trim a trailing slash so a BaseUrl configured as ".../" can't produce a "//v1/intention/"
        // path that Paymob 404s on. The endpoint is surfaced in the error below so a misconfigured
        // BaseUrl (e.g. the legacy accept.paymobsolutions.com host) is diagnosable from the response.
        var intentionUrl = $"{_options.BaseUrl.TrimEnd('/')}/v1/intention/";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, intentionUrl)
        {
            Content = JsonContent.Create(body)
        };
        // Backend secret key authorizes the intention — used server-side only, never sent to a browser.
        httpRequest.Headers.TryAddWithoutValidation("Authorization", $"Token {credentials.SecretKey}");

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(httpRequest, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new PaymentGatewayException($"Could not reach the payment gateway at {intentionUrl}. Please try again.");
        }

        if (!response.IsSuccessStatusCode)
            throw new PaymentGatewayException($"The payment gateway rejected the request ({(int)response.StatusCode}) at {intentionUrl}.");

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        var clientSecret = GetString(root, "client_secret")
            ?? throw new PaymentGatewayException("The payment gateway did not return a client secret.");
        var intentionId = GetString(root, "id") ?? "";
        // The order id that later appears in callbacks as obj.order.id — captured now so the webhook
        // can bind on the SIGNED order.id rather than the unsigned merchant_order_id.
        var orderId = GetString(root, "intention_order_id") ?? GetNestedOrderId(root);

        var checkoutUrl =
            $"{_options.CheckoutBaseUrl}?publicKey={Uri.EscapeDataString(credentials.PublicKey)}&clientSecret={Uri.EscapeDataString(clientSecret)}";

        return new CreatePaymentIntentResult(checkoutUrl, clientSecret, intentionId, orderId);
    }

    public string? ReadCallbackReference(string rawBody) => PaymobCallback.ReadMerchantOrderId(rawBody);

    public GatewayCallbackResult? VerifyAndParseCallback(
        string rawBody, string? receivedHmac, PaymentGatewayCredentials credentials)
    {
        if (!PaymobCallback.TryParse(rawBody, out var tx))
            return null;

        // Verify against the current HMAC secret, then the previous one during a rotation window.
        var verified = PaymobHmac.Verify(tx.CanonicalPayload, receivedHmac, credentials.HmacSecret)
            || (credentials.PreviousHmacSecret is { } prev
                && credentials.PreviousHmacValidUntilUtc is { } until
                && DateTime.UtcNow <= until
                && PaymobHmac.Verify(tx.CanonicalPayload, receivedHmac, prev));
        if (!verified)
            return null;

        var kind = tx.IsRefunded ? GatewayCallbackKind.Refund
            : tx.IsVoided ? GatewayCallbackKind.Void
            : GatewayCallbackKind.Payment;

        return new GatewayCallbackResult(
            kind, tx.Id, tx.OrderId, tx.MerchantOrderId, tx.AmountCents, tx.Currency, tx.IntegrationId,
            tx.Success, tx.Pending, tx.IsRefunded, tx.IsVoided, tx.IsAuth, tx.IsCapture,
            tx.IsStandalonePayment, tx.SourceType, tx.SourceSubType);
    }

    public async Task<RefundResult> RefundAsync(
        RefundRequest request, PaymentGatewayCredentials credentials, CancellationToken ct = default)
    {
        // Refund INITIATION is deferred (design D1): the API key is not stored in v1. Inbound
        // is_refunded/is_voided callbacks are still handled by the webhook.
        if (string.IsNullOrWhiteSpace(credentials.ApiKey))
            return new RefundResult(false, null, "Refunds are not enabled for this account.");

        // Two-step: mint a bearer token from the API key, then post the refund.
        var tokenResponse = await httpClient.PostAsJsonAsync(
            $"{_options.BaseUrl}/api/auth/tokens/", new { api_key = credentials.ApiKey }, ct);
        if (!tokenResponse.IsSuccessStatusCode)
            return new RefundResult(false, null, "Could not authenticate the refund.");

        using var tokenDoc = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct));
        var bearer = GetString(tokenDoc.RootElement, "token");
        if (string.IsNullOrEmpty(bearer))
            return new RefundResult(false, null, "Could not authenticate the refund.");

        using var refundRequest = new HttpRequestMessage(
            HttpMethod.Post, $"{_options.BaseUrl}/api/acceptance/void_refund/refund")
        {
            Content = JsonContent.Create(new { transaction_id = request.GatewayTransactionId, amount_cents = request.AmountCents })
        };
        refundRequest.Headers.TryAddWithoutValidation("Authorization", $"Bearer {bearer}");
        var refundResponse = await httpClient.SendAsync(refundRequest, ct);
        if (!refundResponse.IsSuccessStatusCode)
            return new RefundResult(false, null, $"The gateway rejected the refund ({(int)refundResponse.StatusCode}).");

        using var refundDoc = JsonDocument.Parse(await refundResponse.Content.ReadAsStringAsync(ct));
        return new RefundResult(true, GetString(refundDoc.RootElement, "id"), null);
    }

    private static string? GetString(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined
            ? (el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText())
            : null;

    private static string? GetNestedOrderId(JsonElement root)
    {
        if (root.TryGetProperty("order", out var order))
        {
            if (order.ValueKind == JsonValueKind.Object && order.TryGetProperty("id", out var idEl))
                return idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : idEl.GetRawText();
            if (order.ValueKind is JsonValueKind.Number or JsonValueKind.String)
                return order.GetRawText().Trim('"');
        }
        return null;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
