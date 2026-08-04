namespace TeacherOS.Infrastructure.Security;

/// <summary>
/// Master-key material for encrypting per-tenant payment secrets at rest. Bound from
/// <c>Payments:KeyProtection</c>; the real keys are supplied by environment variables in production
/// (e.g. <c>Payments__KeyProtection__Keys__2024=&lt;base64 32 bytes&gt;</c> and
/// <c>Payments__KeyProtection__ActiveKeyId=2024</c>). A keyed map (not a single value) so the master
/// key can be rotated without orphaning older ciphertext — every key ever used to encrypt must stay
/// here, and the ciphertext envelope records which one produced it.
/// </summary>
public sealed class SecretProtectionOptions
{
    public const string SectionName = "Payments:KeyProtection";

    /// <summary>The dev-only key id shipped in appsettings; ProductionGuards refuses it in Production.</summary>
    public const string DevKeyId = "dev";

    /// <summary>The key id used to ENCRYPT new secrets. Must be present in <see cref="Keys"/>.</summary>
    public string ActiveKeyId { get; set; } = "";

    /// <summary>keyId → base64-encoded 32-byte (AES-256) master key.</summary>
    public Dictionary<string, string> Keys { get; set; } = new();
}
