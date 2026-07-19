namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Encrypts/decrypts sensitive values (e.g. a center's Paymob secret &amp; HMAC keys) at rest.
/// The single canonical protector for payment secrets — one adapter backs it (Data Protection),
/// so ciphertext written anywhere is readable everywhere. Implementations MUST be authenticated
/// (tamper-evident) and MUST fail closed: a decrypt failure throws rather than returning cleartext
/// or an empty string. Deliberately NOT the plaintext pattern used for the WhatsApp token.
/// </summary>
public interface ISecretProtector
{
    /// <summary>Encrypts a plaintext secret into an opaque, self-describing ciphertext string.</summary>
    string Protect(string plaintext);

    /// <summary>Decrypts a ciphertext produced by <see cref="Protect"/>. Throws if it was tampered
    /// with or was produced under a key the current ring can no longer read.</summary>
    string Unprotect(string ciphertext);
}
