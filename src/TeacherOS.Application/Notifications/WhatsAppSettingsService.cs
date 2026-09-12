using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Notifications;

/// <summary>Provider is "wapilot" for the classic paste-credentials flow and "nexuswa"
/// for the QR gateway, whose instances TeacherOS creates itself — the settings screen
/// branches its copy and setup form on it. <see cref="NexusWaAvailable"/> says whether
/// this server can offer the QR option at all (NexusWa configured); when false the screen
/// shows only the classic form, exactly as before the option existed.</summary>
public sealed record WhatsAppSettingsDto(
    bool Configured, string State, string? QrBase64, string? Phone, string? IdInstance, string Provider,
    bool NexusWaAvailable);

public sealed record SaveWhatsAppSettingsRequest(string IdInstance, string ApiToken);

/// <summary>The teacher's own choice of gateway for their center.</summary>
public sealed record SetWhatsAppGatewayRequest(TenantWhatsAppGateway Gateway);

/// <summary>
/// Per-center WhatsApp linking. Classic (WaPilot): the teacher pastes their
/// instance credentials once, then scans the pairing QR right inside Account settings.
/// NexusWa (per-center <c>Tenant.WhatsAppGateway</c>): TeacherOS creates the instance
/// against the server's tenant API key, so "save" needs no credentials — it provisions
/// on first use and the same QR polling takes over. The teacher picks between the two
/// with <see cref="SetGatewayAsync"/>; a platform admin can still force it per center.
/// </summary>
public interface IWhatsAppSettingsService
{
    Task<WhatsAppSettingsDto> GetStatusAsync(CancellationToken ct = default);
    Task<WhatsAppSettingsDto> SaveAsync(SaveWhatsAppSettingsRequest request, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);

    /// <summary>Switches the center between gateways. Only the choice moves: each
    /// gateway's stored link (WaPilot credentials, NexusWa instance) survives a switch, so
    /// going back restores whatever was linked there. NexusWa can only be chosen when the
    /// server has it configured.</summary>
    Task<WhatsAppSettingsDto> SetGatewayAsync(TenantWhatsAppGateway gateway, CancellationToken ct = default);
}

public sealed class WhatsAppSettingsService(
    IRepository<Tenant> tenants,
    ICurrentUser currentUser,
    IWhatsAppSender whatsApp,
    INexusWaGateway nexusWa,
    IUnitOfWork unitOfWork) : IWhatsAppSettingsService
{
    private const string ClassicProvider = "wapilot";
    private const string NexusWaProvider = "nexuswa";

    public async Task<WhatsAppSettingsDto> GetStatusAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        if (tenant.WhatsAppGateway == TenantWhatsAppGateway.NexusWa)
            return await NexusWaStatusAsync(tenant, ct);

        if (string.IsNullOrWhiteSpace(tenant.WhatsAppIdInstance)
            || string.IsNullOrWhiteSpace(tenant.WhatsAppApiToken))
            return new WhatsAppSettingsDto(false, "notConfigured", null, null, null, ClassicProvider,
                nexusWa.IsConfigured);

        var state = await whatsApp.GetInstanceStateAsync(
            tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, ct);
        return new WhatsAppSettingsDto(true, state.State, state.QrBase64, state.Phone,
            tenant.WhatsAppIdInstance, ClassicProvider, nexusWa.IsConfigured);
    }

    public async Task<WhatsAppSettingsDto> SaveAsync(
        SaveWhatsAppSettingsRequest request, CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        if (tenant.WhatsAppGateway == TenantWhatsAppGateway.NexusWa)
            return await ConnectNexusWaAsync(tenant, ct);

        if (string.IsNullOrWhiteSpace(request.IdInstance) || string.IsNullOrWhiteSpace(request.ApiToken))
            throw new ConflictException(ValidationMessages.L(
                "Both the instance id and the API token are required.",
                "معرّف النسخة ورمز الـ API كلاهما مطلوب."));

        tenant.WhatsAppIdInstance = request.IdInstance.Trim();
        tenant.WhatsAppApiToken = request.ApiToken.Trim();
        await unitOfWork.SaveChangesAsync(ct);
        return await GetStatusAsync(ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        if (tenant.WhatsAppGateway == TenantWhatsAppGateway.NexusWa)
        {
            // Delete the instance on the platform so unlinks stop piling up instances there,
            // then forget the id locally. Best-effort: a refused delete still clears the id
            // (the teacher is never stuck) and the next connect provisions afresh. The
            // WaPilot columns are untouched either way — flipping the flag back must restore
            // the old link.
            if (!string.IsNullOrWhiteSpace(tenant.NexusWaInstanceId))
                await nexusWa.DeleteInstanceAsync(tenant.NexusWaInstanceId, ct);
            tenant.NexusWaInstanceId = null;
            await unitOfWork.SaveChangesAsync(ct);
            return;
        }

        tenant.WhatsAppIdInstance = null;
        tenant.WhatsAppApiToken = null;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<WhatsAppSettingsDto> SetGatewayAsync(
        TenantWhatsAppGateway gateway, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(gateway))
            throw new ConflictException(ValidationMessages.L(
                "Unknown WhatsApp gateway.", "بوابة واتساب غير معروفة."));
        if (gateway == TenantWhatsAppGateway.NexusWa && !nexusWa.IsConfigured)
            throw new ConflictException(ValidationMessages.L(
                "The QR connection option is not available on this server yet.",
                "خيار الربط بالكود غير متاح على هذا الخادم بعد."));

        var tenant = await RequireTenantAsync(ct);
        if (tenant.WhatsAppGateway != gateway)
        {
            tenant.WhatsAppGateway = gateway;
            await unitOfWork.SaveChangesAsync(ct);
        }
        return await GetStatusAsync(ct);
    }

    private async Task<WhatsAppSettingsDto> NexusWaStatusAsync(Tenant tenant, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tenant.NexusWaInstanceId))
            return new WhatsAppSettingsDto(false, "notConfigured", null, null, null, NexusWaProvider,
                nexusWa.IsConfigured);

        var state = await nexusWa.GetInstanceStateAsync(tenant.NexusWaInstanceId, ct);
        return new WhatsAppSettingsDto(true, state.State, state.QrBase64, state.Phone,
            tenant.NexusWaInstanceId, NexusWaProvider, nexusWa.IsConfigured);
    }

    /// <summary>First "save" on the pilot gateway: create the center's instance (named
    /// after the slug, which is unique), persist the id immediately — a failed start must
    /// not orphan a created instance — then start it so the QR poll can begin.</summary>
    private async Task<WhatsAppSettingsDto> ConnectNexusWaAsync(Tenant tenant, CancellationToken ct)
    {
        if (!nexusWa.IsConfigured)
            throw new ConflictException(ValidationMessages.L(
                "The NexusWa gateway is not configured on this server yet.",
                "بوابة NexusWa غير مهيأة على هذا الخادم بعد."));

        if (string.IsNullOrWhiteSpace(tenant.NexusWaInstanceId))
        {
            var instanceId = await nexusWa.CreateInstanceAsync(tenant.Slug, ct)
                ?? throw new ConflictException(ValidationMessages.L(
                    "Could not create the WhatsApp instance. Try again shortly.",
                    "تعذّر إنشاء نسخة واتساب. حاول مجددًا بعد قليل."));
            tenant.NexusWaInstanceId = instanceId;
            await unitOfWork.SaveChangesAsync(ct);
            await nexusWa.StartInstanceAsync(instanceId, ct);
        }

        return await NexusWaStatusAsync(tenant, ct);
    }

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstAsync(t => t.Id == tenantId, ct);
    }
}
