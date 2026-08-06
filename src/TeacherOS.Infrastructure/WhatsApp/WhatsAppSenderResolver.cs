using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Infrastructure.WhatsApp;

/// <summary>
/// The one place that turns a center's gateway flag into a sender. Null or WaPilot →
/// the server-default sender (WaPilot, or Green-API where configured) with the center's
/// classic credentials — exactly the pre-NexusWa behaviour. NexusWa → the pilot sender
/// with the center's NexusWa instance id (no per-call token; auth is the server API key).
/// </summary>
public sealed class WhatsAppSenderResolver(
    IWhatsAppSender defaultSender,
    NexusWaWhatsAppSender nexusWa) : IWhatsAppSenderResolver
{
    public TenantWhatsAppRoute Resolve(
        TenantWhatsAppGateway? gateway,
        string? waPilotIdInstance,
        string? waPilotApiToken,
        string? nexusWaInstanceId) =>
        gateway == TenantWhatsAppGateway.NexusWa
            ? new TenantWhatsAppRoute(nexusWa, nexusWaInstanceId, null,
                !string.IsNullOrWhiteSpace(nexusWaInstanceId))
            : new TenantWhatsAppRoute(defaultSender, waPilotIdInstance, waPilotApiToken,
                !string.IsNullOrWhiteSpace(waPilotIdInstance)
                && !string.IsNullOrWhiteSpace(waPilotApiToken));
}
