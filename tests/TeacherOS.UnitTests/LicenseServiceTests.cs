using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Licensing;
using Xunit;

namespace TeacherOS.UnitTests;

public class LicenseServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static (string PublicKey, string Serial) IssueSerial(
        DateTime issuedUtc, int months, string product = "TeacherOS", string customer = "Test Center")
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new { product, customer, issuedUtc, expiresUtc = issuedUtc.AddMonths(months) }, JsonOptions);
        var signature = ecdsa.SignData(payload, HashAlgorithmName.SHA256);
        var serial = $"TOS1.{Base64Url.Encode(payload)}.{Base64Url.Encode(signature)}";
        return (Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()), serial);
    }

    private static EcdsaLicenseService CreateService(string publicKey, string serial, FakeClock clock) =>
        new(Options.Create(new LicenseOptions { PublicKey = publicKey, SerialNumber = serial }), clock);

    [Fact]
    public void ValidSerial_WithinThreeMonths_IsValid()
    {
        var clock = new FakeClock();
        var (publicKey, serial) = IssueSerial(clock.UtcNow.AddDays(-10), months: 3);

        var status = CreateService(publicKey, serial, clock).GetStatus();

        Assert.True(status.IsValid);
        Assert.Equal("Test Center", status.Customer);
        Assert.True(status.DaysRemaining is > 70 and < 90);
    }

    [Fact]
    public void ExpiredSerial_IsRejected()
    {
        var clock = new FakeClock();
        var (publicKey, serial) = IssueSerial(clock.UtcNow.AddMonths(-4), months: 3);

        var status = CreateService(publicKey, serial, clock).GetStatus();

        Assert.False(status.IsValid);
        Assert.Contains("expired", status.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SerialBecomesInvalid_ExactlyAtExpiry()
    {
        var clock = new FakeClock();
        var issued = clock.UtcNow;
        var (publicKey, serial) = IssueSerial(issued, months: 3);
        var service = CreateService(publicKey, serial, clock);

        Assert.True(service.GetStatus().IsValid);

        clock.UtcNow = issued.AddMonths(3); // 3-month boundary
        Assert.False(service.GetStatus().IsValid);
    }

    [Fact]
    public void TamperedPayload_FailsSignatureCheck()
    {
        var clock = new FakeClock();
        var (publicKey, serial) = IssueSerial(clock.UtcNow, months: 3);

        // Extend the expiry inside the payload without re-signing.
        var parts = serial.Split('.');
        var json = System.Text.Encoding.UTF8.GetString(Base64Url.Decode(parts[1]))
            .Replace("2026-10", "2036-10");
        var tampered = $"{parts[0]}.{Base64Url.Encode(System.Text.Encoding.UTF8.GetBytes(json))}.{parts[2]}";

        var status = CreateService(publicKey, tampered, clock).GetStatus();

        Assert.False(status.IsValid);
        Assert.Contains("signature", status.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SerialSignedByDifferentKey_IsRejected()
    {
        var clock = new FakeClock();
        var (_, serial) = IssueSerial(clock.UtcNow, months: 3);
        var (otherPublicKey, _) = IssueSerial(clock.UtcNow, months: 3);

        var status = CreateService(otherPublicKey, serial, clock).GetStatus();

        Assert.False(status.IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-serial")]
    [InlineData("TOS1.only-two")]
    public void MissingOrMalformedSerial_IsRejected(string? serial)
    {
        var clock = new FakeClock();
        var (publicKey, _) = IssueSerial(clock.UtcNow, months: 3);

        var status = CreateService(publicKey, serial ?? "", clock).GetStatus();

        Assert.False(status.IsValid);
    }

    [Fact]
    public void SerialForDifferentProduct_IsRejected()
    {
        var clock = new FakeClock();
        var (publicKey, serial) = IssueSerial(clock.UtcNow, months: 3, product: "OtherApp");

        var status = CreateService(publicKey, serial, clock).GetStatus();

        Assert.False(status.IsValid);
        Assert.Contains("product", status.FailureReason, StringComparison.OrdinalIgnoreCase);
    }
}
