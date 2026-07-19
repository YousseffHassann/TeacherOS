using TeacherOS.Infrastructure.Payments;
using Xunit;

namespace TeacherOS.UnitTests;

public class PaymobCallbackTests
{
    private static PaymobTestData.Fields Sample => new(Id: 123456789, OrderId: 987654321, MerchantOrderId: "ref-abc");

    [Fact]
    public void TryParse_ExtractsFields_AndBuildsCanonicalMatchingTheSignedOrder()
    {
        var f = Sample;

        Assert.True(PaymobCallback.TryParse(PaymobTestData.Json(f), out var tx));

        Assert.Equal("123456789", tx.Id);
        Assert.Equal("987654321", tx.OrderId);
        Assert.Equal("ref-abc", tx.MerchantOrderId);
        Assert.Equal(5000, tx.AmountCents);
        Assert.Equal("EGP", tx.Currency);
        Assert.Equal(100200, tx.IntegrationId);
        Assert.True(tx.Success);
        Assert.True(tx.IsStandalonePayment);
        // The production canonical must equal the independently-built one (field-order guard).
        Assert.Equal(PaymobTestData.Canonical(f), tx.CanonicalPayload);
    }

    [Fact]
    public void Verify_AcceptsCorrectSignature()
    {
        var f = Sample;
        PaymobCallback.TryParse(PaymobTestData.Json(f), out var tx);

        Assert.True(PaymobHmac.Verify(tx.CanonicalPayload, PaymobTestData.Hmac(f), PaymobTestData.HmacSecret));
    }

    [Fact]
    public void Verify_RejectsTamperedSignature_AndWrongSecret()
    {
        var f = Sample;
        PaymobCallback.TryParse(PaymobTestData.Json(f), out var tx);
        var good = PaymobTestData.Hmac(f);
        var tampered = (good[0] == 'a' ? 'b' : 'a') + good[1..];

        Assert.False(PaymobHmac.Verify(tx.CanonicalPayload, tampered, PaymobTestData.HmacSecret));
        Assert.False(PaymobHmac.Verify(tx.CanonicalPayload, good, "the-wrong-secret"));
        Assert.False(PaymobHmac.Verify(tx.CanonicalPayload, null, PaymobTestData.HmacSecret));
        Assert.False(PaymobHmac.Verify(tx.CanonicalPayload, "not-hex-zz", PaymobTestData.HmacSecret));
    }

    [Fact]
    public void ReadMerchantOrderId_ReadsReferenceWithoutVerification()
    {
        var f = Sample with { MerchantOrderId = "ref-xyz" };
        Assert.Equal("ref-xyz", PaymobCallback.ReadMerchantOrderId(PaymobTestData.Json(f)));
        Assert.Null(PaymobCallback.ReadMerchantOrderId("not json"));
    }
}
