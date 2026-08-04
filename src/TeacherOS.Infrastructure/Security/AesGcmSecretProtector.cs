using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Security;

/// <summary>
/// <see cref="ISecretProtector"/> using AES-256-GCM (authenticated encryption) with a master key
/// taken from configuration/environment. The ciphertext is a self-describing envelope
/// <c>[version][keyIdLen][keyId][nonce(12)][tag(16)][ciphertext]</c> (base64): a fresh CSPRNG nonce
/// per call, and the embedded keyId lets a rotated master key still decrypt older secrets. GCM's
/// tag makes <see cref="Unprotect"/> fail closed — a tampered or wrong-key payload throws rather
/// than returning cleartext.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly string _activeKeyId;
    private readonly IReadOnlyDictionary<string, byte[]> _keys;

    public AesGcmSecretProtector(IOptions<SecretProtectionOptions> options)
    {
        var value = options.Value;
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (id, base64) in value.Keys)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(base64); }
            catch (FormatException) { throw new InvalidOperationException($"Payments:KeyProtection:Keys:{id} is not valid base64."); }
            if (bytes.Length != 32)
                throw new InvalidOperationException($"Payments:KeyProtection:Keys:{id} must be 32 bytes (base64) for AES-256.");
            keys[id] = bytes;
        }

        if (string.IsNullOrWhiteSpace(value.ActiveKeyId) || !keys.ContainsKey(value.ActiveKeyId))
            throw new InvalidOperationException("Payments:KeyProtection:ActiveKeyId must be set and present in Keys.");

        _activeKeyId = value.ActiveKeyId;
        _keys = keys;
    }

    public string Protect(string plaintext)
    {
        var keyId = Encoding.UTF8.GetBytes(_activeKeyId);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(_keys[_activeKeyId], TagSize))
            aes.Encrypt(nonce, plain, cipher, tag);

        var envelope = new byte[2 + keyId.Length + NonceSize + TagSize + cipher.Length];
        var pos = 0;
        envelope[pos++] = Version;
        envelope[pos++] = (byte)keyId.Length;
        Buffer.BlockCopy(keyId, 0, envelope, pos, keyId.Length); pos += keyId.Length;
        Buffer.BlockCopy(nonce, 0, envelope, pos, NonceSize); pos += NonceSize;
        Buffer.BlockCopy(tag, 0, envelope, pos, TagSize); pos += TagSize;
        Buffer.BlockCopy(cipher, 0, envelope, pos, cipher.Length);
        return Convert.ToBase64String(envelope);
    }

    public string Unprotect(string ciphertext)
    {
        var envelope = Convert.FromBase64String(ciphertext);
        var pos = 0;
        if (envelope.Length < 2 || envelope[pos++] != Version)
            throw new CryptographicException("Unsupported secret envelope.");
        int keyIdLen = envelope[pos++];
        if (envelope.Length < pos + keyIdLen + NonceSize + TagSize)
            throw new CryptographicException("Malformed secret envelope.");

        var keyId = Encoding.UTF8.GetString(envelope, pos, keyIdLen); pos += keyIdLen;
        if (!_keys.TryGetValue(keyId, out var key))
            throw new CryptographicException($"No master key '{keyId}' is configured to decrypt this secret.");

        var nonce = new byte[NonceSize];
        Buffer.BlockCopy(envelope, pos, nonce, 0, NonceSize); pos += NonceSize;
        var tag = new byte[TagSize];
        Buffer.BlockCopy(envelope, pos, tag, 0, TagSize); pos += TagSize;
        var cipher = new byte[envelope.Length - pos];
        Buffer.BlockCopy(envelope, pos, cipher, 0, cipher.Length);

        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, cipher, tag, plain); // throws on tamper / wrong key (fail closed)
        return Encoding.UTF8.GetString(plain);
    }
}
