using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Payments;
using TeacherOS.Infrastructure.Payments;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Builds signed Kashier webhooks the way their docs describe, independently of production code.</summary>
internal static class KashierTestData
{
    public const string ApiKey = "test-payment-api-key";

    private static readonly string[] SignedKeys =
        ["amount", "channel", "currency", "kashierOrderId", "merchantOrderId", "method", "orderReference", "status", "transactionId", "transactionResponseCode"];

    public static Dictionary<string, object> Data(string reference, decimal amount = 50, string status = "SUCCESS",
        string transactionId = "TX-1", string method = "card", string currency = "EGP") => new()
    {
        ["merchantOrderId"] = reference, ["kashierOrderId"] = "9ad06b17", ["orderReference"] = "TEST-ORD-1",
        ["transactionId"] = transactionId, ["status"] = status, ["method"] = method, ["amount"] = amount,
        ["currency"] = currency, ["channel"] = "online | e-commerce", ["transactionResponseCode"] = "00",
        ["signatureKeys"] = SignedKeys
    };

    public static string Body(Dictionary<string, object> data, string eventName = "pay") =>
        JsonSerializer.Serialize(new Dictionary<string, object> { ["event"] = eventName, ["data"] = data });

    public static string Sign(Dictionary<string, object> data) => Hmac(string.Join('&',
        SignedKeys.Select(k => $"{k}={Uri.EscapeDataString(Convert.ToString(data[k], System.Globalization.CultureInfo.InvariantCulture)!)}")));

    public static string Hmac(string payload) => Convert.ToHexStringLower(
        System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(ApiKey), Encoding.UTF8.GetBytes(payload)));
}

public class KashierGatewayTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string Sent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Sent = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private readonly FakeClock _clock = new();

    private static PaymentGatewayCredentials Creds(PaymentEnvironment environment = PaymentEnvironment.Test) => new(
        PaymentProvider.Kashier, environment, SecretKey: "ksk_test_abc", PublicKey: "MID-1-1",
        HmacSecret: KashierTestData.ApiKey, null, null, [], null);

    private (KashierPaymentGateway Gateway, StubHandler Http) Gateway(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var http = new StubHandler(status, body);
        return (new KashierPaymentGateway(new HttpClient(http), Options.Create(new KashierOptions()), _clock,
            NullLogger<KashierPaymentGateway>.Instance), http);
    }

    private static CreatePaymentIntentRequest Session(params OnlinePaymentMethod[] methods) => new(
        120050, "EGP", "ref-1", "Tuition", new PaymentBillingData("Ali", "A", "b@x.app", "010"), [],
        "https://c.example/hook", "https://c.example/return/ref-1", null, methods);

    private static CreateKioskCodeRequest Kiosk(long cents = 120000) =>
        new(cents, "EGP", "ref-1", "01012345678", "https://c.example/hook", "https://c.example/return/ref-1");

    // --- Kashier's own published examples ---

    [Fact]
    public void OrderHash_MatchesKashiersPublishedExample() =>
        Assert.Equal("606a8a1307d64caf4e2e9bb724738f115a8972c27eccb2a8acd9194c357e4bec",
            KashierSignature.OrderHash("mid-0-1", "99", "20", "EGP", "11111"));

    [Fact]
    public void Webhook_MatchesKashiersPublishedExample()
    {
        const string body = """
            {"event":"pay","data":{"amount":1,"channel":"online | e-commerce","currency":"EGP",
            "kashierOrderId":"9ad06b17-755b-4e21-9774-aff3e2726ac9","merchantOrderId":"1653481557813","method":"card",
            "orderReference":"TEST-ORD-38855","status":"SUCCESS","transactionId":"TX-249893963","transactionResponseCode":"00",
            "signatureKeys":["transactionResponseCode","amount","channel","currency","kashierOrderId","merchantOrderId","method","orderReference","status","transactionId"]}}
            """;

        var result = KashierCallback.VerifyAndParse(body, "9610477b2255b2a8ef84fd89adfaa5f1305ff9c20324205851890f1ea03109f4", "11111");

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(100, result.AmountCents);
        Assert.Equal("1653481557813", result.SpecialReference);
        Assert.Equal("card", result.SourceType);
    }

    // --- Forgery ---

    [Fact]
    public void Webhook_RejectsARedirectSignature_ReplayedAsAWebhook()
    {
        // The browser redirect after a DECLINED payment is signed with the same key, so the payer
        // holds a genuine signature over this string. Naming it as one "signed key" must not work.
        const string redirect = "paymentStatus=FAILURE&cardDataToken=null&maskedCard=null&merchantOrderId=ref-1&orderId=1&cardBrand=null&orderReference=1&transactionId=TX-1&amount=50&currency=EGP";
        var data = KashierTestData.Data("ref-1");
        var split = redirect.LastIndexOf('=');
        data["signatureKeys"] = new[] { redirect[..split] };
        data[redirect[..split]] = redirect[(split + 1)..];

        Assert.Null(KashierCallback.VerifyAndParse(KashierTestData.Body(data), KashierTestData.Hmac(redirect), KashierTestData.ApiKey));
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("currency")]
    [InlineData("merchantOrderId")]
    [InlineData("status")]
    [InlineData("transactionId")]
    public void Webhook_RejectsAnEventThatLeavesACriticalFieldUnsigned(string field)
    {
        var data = KashierTestData.Data("ref-1");
        var keys = ((string[])data["signatureKeys"]).Where(k => k != field).ToArray();
        data["signatureKeys"] = keys;
        var signature = KashierTestData.Hmac(string.Join('&', keys.Select(k => $"{k}={Uri.EscapeDataString(data[k].ToString()!)}")));

        Assert.Null(KashierCallback.VerifyAndParse(KashierTestData.Body(data), signature, KashierTestData.ApiKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"event":"pay"}""")]
    [InlineData("""{"event":"pay","data":{"signatureKeys":"amount"}}""")]
    public void Webhook_MalformedBodies_AreRejectedQuietly(string body)
    {
        Assert.Null(KashierCallback.ReadMerchantOrderId(body));
        Assert.Null(KashierCallback.VerifyAndParse(body, "00", KashierTestData.ApiKey));
    }

    // --- What counts as money ---

    [Theory]
    [InlineData("pay", "SUCCESS", true, false)]
    [InlineData("capture", "SUCCESS", true, false)]
    [InlineData("pay", "FAILURE", false, false)]
    [InlineData("pay", "PENDING", false, true)]
    [InlineData("authorize", "SUCCESS", false, true)]
    [InlineData("generate_code", "SUCCESS", false, true)] // a code exists; nobody has paid yet
    [InlineData("reject", "SUCCESS", false, false)]
    public void Webhook_OnlyPayAndCaptureCollectMoney(string eventName, string status, bool success, bool pending)
    {
        var data = KashierTestData.Data("ref-1", status: status);
        var result = KashierCallback.VerifyAndParse(KashierTestData.Body(data, eventName), KashierTestData.Sign(data), KashierTestData.ApiKey)!;
        Assert.Equal(success, result.Success);
        Assert.Equal(pending, result.Pending);
    }

    private static string Lookup(string orderStatus, string operation, string reference = "ref-1") => $$"""
        {"status":"SUCCESS","data":[{"merchantOrderId":"{{reference}}","orderId":"o1","status":"{{orderStatus}}","method":"basata",
        "transactions":[{"operation":"generate_code","status":"SUCCESS","transactionId":"TX-0","amount":50,"currency":"EGP"},
        {"operation":"{{operation}}","status":"SUCCESS","transactionId":"TX-9","amount":50.5,"currency":"EGP"}]}]}
        """;

    [Fact]
    public async Task Lookup_FindsOnlyACompletedPaymentOfExactlyThisReference()
    {
        var (gateway, http) = Gateway(Lookup("CAPTURED", "pay"));
        var found = await gateway.FindCompletedPaymentAsync("ref-1", Creds());
        Assert.Equal("TX-9", found!.GatewayTransactionId);
        Assert.Equal(5050, found.AmountCents);
        Assert.Equal("https://test-api.kashier.io/v3/payment/orders?search=ref-1", http.Request!.RequestUri!.ToString());

        Assert.Null(KashierCallback.FindCompletedPayment(Lookup("INITIATED", "pay"), "ref-1"));
        Assert.Null(KashierCallback.FindCompletedPayment(Lookup("CAPTURED", "generate_code"), "ref-1"));
        Assert.Null(KashierCallback.FindCompletedPayment(Lookup("CAPTURED", "pay", "ref-12"), "ref-1")); // partial match
    }

    // --- Requests ---

    [Fact]
    public async Task Session_SendsTheDocumentedRequest()
    {
        var (gateway, http) = Gateway("""{"status":"CREATED","sessionId":"s1","clientSecret":"kcs","sessionUrl":"https://payments.kashier.io/sessions/s1#kcs"}""");

        var result = await gateway.CreatePaymentIntentAsync(Session(OnlinePaymentMethod.Card, OnlinePaymentMethod.Wallet), Creds());

        Assert.Equal("https://payments.kashier.io/sessions/s1#kcs", result.CheckoutUrl); // the # part is the secret: untouched
        Assert.Null(result.GatewayOrderId);
        Assert.Equal("https://test-api.kashier.io/v3/payment/sessions", http.Request!.RequestUri!.ToString());
        Assert.Equal("ksk_test_abc", Assert.Single(http.Request.Headers.GetValues("Authorization")));
        Assert.Equal(KashierTestData.ApiKey, Assert.Single(http.Request.Headers.GetValues("api-key")));
        var sent = JsonDocument.Parse(http.Sent).RootElement;
        Assert.Equal("1200.5", sent.GetProperty("amount").GetString());
        Assert.Equal("card,wallet", sent.GetProperty("allowedMethods").GetString());
        Assert.Equal("ref-1", sent.GetProperty("order").GetString());
        Assert.Equal("MID-1-1", sent.GetProperty("merchantId").GetString());
        Assert.Equal("https://c.example/hook", sent.GetProperty("serverWebhook").GetString());
        Assert.Equal("2026-07-05T13:00:00.000Z", sent.GetProperty("expireAt").GetString());
    }

    [Fact]
    public async Task Session_RefusesACheckoutUrlThatIsNotAnHttpsPage()
    {
        var (gateway, _) = Gateway("""{"sessionUrl":"javascript:alert(1)"}""");
        await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CreatePaymentIntentAsync(Session(OnlinePaymentMethod.Card), Creds()));
    }

    private static string KioskResponse(string expireAt) =>
        """{"status":"SUCCESS","response":{"status":"SUCCESS","paymentMethod":{"type":"BASATA","basata":{"referenceCode":"7788990011","expireAt":"EXPIRY"}},"order":{"systemOrderId":"sys-1"}}}"""
            .Replace("EXPIRY", expireAt);

    [Fact]
    public async Task Kiosk_SignsAndSendsTheDocumentedRequest()
    {
        var (gateway, http) = Gateway(KioskResponse("2026-07-06T12:00:00.000Z"));

        var result = await gateway.CreateKioskCodeAsync(Kiosk(), Creds(PaymentEnvironment.Live));

        Assert.Equal("7788990011", result.Code);
        Assert.Equal(new DateTime(2026, 7, 6, 12, 0, 0, DateTimeKind.Utc), result.ExpiresAtUtc);
        Assert.Equal("https://fep.kashier.io/v3/orders", http.Request!.RequestUri!.ToString());
        Assert.Equal(KashierTestData.Hmac("/?payment=MID-1-1.ref-1.1200.EGP"), Assert.Single(http.Request.Headers.GetValues("Kashier-Hash")));
        Assert.Contains("\"amount\":1200,", http.Sent); // the same text the hash covers
        Assert.Contains("\"mobileNumber\":\"01012345678\"", http.Sent);
        Assert.Contains("\"apiOperation\":\"GENERATE_CODE\"", http.Sent);
    }

    [Fact]
    public async Task Kiosk_AnExpiryInThePast_IsTreatedAsUnknown()
    {
        var (gateway, _) = Gateway(KioskResponse("2026-07-05T11:00:00.000Z"));
        Assert.Null((await gateway.CreateKioskCodeAsync(Kiosk(), Creds())).ExpiresAtUtc);
    }

    [Theory]
    [InlineData("""{"status":"FAILURE","messages":{"en":"Method not enabled"}}""", HttpStatusCode.OK)]
    [InlineData("""{"message":"Forbidden"}""", HttpStatusCode.Forbidden)]
    [InlineData("<html>bad gateway</html>", HttpStatusCode.BadGateway)]
    public async Task Kiosk_AnythingButACode_IsAnErrorNotASilentSuccess(string body, HttpStatusCode status)
    {
        var (gateway, _) = Gateway(body, status);
        await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CreateKioskCodeAsync(Kiosk(), Creds()));
    }
}
