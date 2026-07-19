using Microsoft.AspNetCore.DataProtection;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Security;

/// <summary>
/// <see cref="ISecretProtector"/> backed by ASP.NET Core Data Protection (authenticated
/// AES-256-CBC + HMAC-SHA256). The key ring is persisted to the database (see
/// <c>AddInfrastructure</c>) so it survives container redeploys — an ephemeral ring would
/// orphan every encrypted tenant secret. <see cref="IDataProtector.Unprotect"/> throws on a
/// tampered or unreadable payload, giving the required fail-closed behaviour for free.
/// </summary>
public sealed class DataProtectionSecretProtector : ISecretProtector
{
    // Purpose string binds ciphertext to this use — a payment secret can never be unprotected
    // as anything else. Versioned so a future scheme change is explicit.
    private const string Purpose = "TeacherOS.Payments.PaymobSecrets.v1";

    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector(Purpose);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
