using Microsoft.AspNetCore.DataProtection;
using TeacherOS.Infrastructure.Security;
using Xunit;

namespace TeacherOS.UnitTests;

public class DataProtectionSecretProtectorTests
{
    private static DataProtectionSecretProtector NewProtector() =>
        new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Protect_Unprotect_RoundTrips()
    {
        var protector = NewProtector();
        const string secret = "egy_sk_test_super-secret-value";

        var cipher = protector.Protect(secret);

        Assert.NotEqual(secret, cipher);            // stored value is not the plaintext
        Assert.Equal(secret, protector.Unprotect(cipher));
    }

    [Fact]
    public void Unprotect_TamperedCiphertext_ThrowsFailClosed()
    {
        var protector = NewProtector();
        var cipher = protector.Protect("egy_sk_test_value");

        // Flip a character in the middle of the ciphertext.
        var tampered = cipher[..10] + (cipher[10] == 'A' ? 'B' : 'A') + cipher[11..];

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => protector.Unprotect(tampered));
    }

    [Fact]
    public void Ciphertext_IsNonDeterministic()
    {
        var protector = NewProtector();
        // Two encryptions of the same plaintext differ (fresh IV) — must never be indexed/compared.
        Assert.NotEqual(protector.Protect("same"), protector.Protect("same"));
    }
}
