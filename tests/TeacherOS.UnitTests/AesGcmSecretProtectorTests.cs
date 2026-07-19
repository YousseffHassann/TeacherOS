using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Security;
using Xunit;

namespace TeacherOS.UnitTests;

public class AesGcmSecretProtectorTests
{
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static AesGcmSecretProtector Protector(string activeKeyId, params (string id, string base64)[] keys)
    {
        var options = new SecretProtectionOptions { ActiveKeyId = activeKeyId };
        foreach (var (id, base64) in keys)
            options.Keys[id] = base64;
        return new AesGcmSecretProtector(Options.Create(options));
    }

    [Fact]
    public void Protect_Unprotect_RoundTrips()
    {
        var protector = Protector("v1", ("v1", NewKey()));
        const string secret = "egy_sk_test_super-secret-value";

        var cipher = protector.Protect(secret);

        Assert.NotEqual(secret, cipher);
        Assert.Equal(secret, protector.Unprotect(cipher));
    }

    [Fact]
    public void Ciphertext_IsNonDeterministic()
    {
        var protector = Protector("v1", ("v1", NewKey()));
        Assert.NotEqual(protector.Protect("same"), protector.Protect("same")); // fresh nonce per call
    }

    [Fact]
    public void Unprotect_TamperedCiphertext_ThrowsFailClosed()
    {
        var protector = Protector("v1", ("v1", NewKey()));
        var cipher = Convert.FromBase64String(protector.Protect("egy_sk_test_value"));
        cipher[^1] ^= 0xFF; // flip a ciphertext byte → GCM tag check fails

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(Convert.ToBase64String(cipher)));
    }

    [Fact]
    public void Unprotect_WrongKey_Throws()
    {
        var cipher = Protector("v1", ("v1", NewKey())).Protect("secret");
        // Same key id, different key material.
        var other = Protector("v1", ("v1", NewKey()));
        Assert.ThrowsAny<CryptographicException>(() => other.Unprotect(cipher));
    }

    [Fact]
    public void Rotation_OldCiphertext_StillDecryptsUnderRetainedKey()
    {
        var v1 = NewKey();
        var v2 = NewKey();
        var oldCipher = Protector("v1", ("v1", v1)).Protect("egy_sk_test_old");

        // Active key rotated to v2, but v1 is retained → the embedded key id lets it decrypt.
        var rotated = Protector("v2", ("v1", v1), ("v2", v2));
        Assert.Equal("egy_sk_test_old", rotated.Unprotect(oldCipher));
        // New writes use v2.
        Assert.Equal("new", rotated.Unprotect(rotated.Protect("new")));
    }

    [Fact]
    public void Construction_RejectsMissingActiveKeyOrBadKeyLength()
    {
        Assert.Throws<InvalidOperationException>(() => Protector("missing", ("v1", NewKey())));
        Assert.Throws<InvalidOperationException>(() =>
            Protector("v1", ("v1", Convert.ToBase64String(new byte[16])))); // 16 bytes, not 32
    }
}
