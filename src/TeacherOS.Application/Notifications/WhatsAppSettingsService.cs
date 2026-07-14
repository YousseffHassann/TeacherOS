using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Notifications;

public sealed record WhatsAppSettingsDto(
    bool Configured, string State, string? QrBase64, string? Phone, string? IdInstance);

public sealed record SaveWhatsAppSettingsRequest(string IdInstance, string ApiToken);

/// <summary>
/// Per-center WhatsApp linking: the teacher pastes their Green-API instance
/// credentials once, then scans the pairing QR right inside Account settings —
/// notifications then go out from the center's own number.
/// </summary>
public interface IWhatsAppSettingsService
{
    Task<WhatsAppSettingsDto> GetStatusAsync(CancellationToken ct = default);
    Task<WhatsAppSettingsDto> SaveAsync(SaveWhatsAppSettingsRequest request, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public sealed class WhatsAppSettingsService(
    IRepository<Tenant> tenants,
    ICurrentUser currentUser,
    IWhatsAppSender whatsApp,
    IUnitOfWork unitOfWork) : IWhatsAppSettingsService
{
    public async Task<WhatsAppSettingsDto> GetStatusAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        if (string.IsNullOrWhiteSpace(tenant.WhatsAppIdInstance)
            || string.IsNullOrWhiteSpace(tenant.WhatsAppApiToken))
            return new WhatsAppSettingsDto(false, "notConfigured", null, null, null);

        var state = await whatsApp.GetInstanceStateAsync(
            tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, ct);
        return new WhatsAppSettingsDto(true, state.State, state.QrBase64, state.Phone,
            tenant.WhatsAppIdInstance);
    }

    public async Task<WhatsAppSettingsDto> SaveAsync(
        SaveWhatsAppSettingsRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.IdInstance) || string.IsNullOrWhiteSpace(request.ApiToken))
            throw new ConflictException(ValidationMessages.L(
                "Both the instance id and the API token are required.",
                "معرّف النسخة ورمز الـ API كلاهما مطلوب."));

        var tenant = await RequireTenantAsync(ct);
        tenant.WhatsAppIdInstance = request.IdInstance.Trim();
        tenant.WhatsAppApiToken = request.ApiToken.Trim();
        await unitOfWork.SaveChangesAsync(ct);
        return await GetStatusAsync(ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        tenant.WhatsAppIdInstance = null;
        tenant.WhatsAppApiToken = null;
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstAsync(t => t.Id == tenantId, ct);
    }
}
