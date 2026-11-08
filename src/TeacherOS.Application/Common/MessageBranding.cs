using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Common;

/// <summary>
/// The "who is this from" line every message leaving the app carries (WhatsApp, Telegram,
/// device push): the center's name next to the Muthabr mark, so a parent reading a chat
/// or a lock screen knows which center wrote and through what.
/// </summary>
public static class MessageBranding
{
    public const string Product = "Muthabr | مثابر";

    /// <summary>The center's display name: Arabic when it has one (centers and families
    /// are Arabic-first), the English name otherwise.</summary>
    public static string? CenterName(string? name, string? nameAr) =>
        !string.IsNullOrWhiteSpace(nameAr) ? nameAr.Trim()
        : !string.IsNullOrWhiteSpace(name) ? name.Trim()
        : null;

    /// <summary>"Center | Muthabr | مثابر", or the Muthabr mark alone when the center is unknown.</summary>
    public static string Signature(string? centerName) =>
        string.IsNullOrWhiteSpace(centerName) ? Product : $"{centerName.Trim()} | {Product}";

    /// <summary>A chat message (WhatsApp, Telegram) opened by the signature line.</summary>
    public static string WithHeader(string text, string? centerName) =>
        $"🏫 {Signature(centerName)}\n\n{text}";

    /// <summary>Looks up a center's display name; null when the center is not found.</summary>
    public static async Task<string?> CenterNameAsync(
        IRepository<Tenant> tenants, Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await tenants.Query()
            .Where(t => t.Id == tenantId)
            .Select(t => new { t.Name, t.NameAr })
            .FirstOrDefaultAsync(ct);
        return tenant is null ? null : CenterName(tenant.Name, tenant.NameAr);
    }
}
