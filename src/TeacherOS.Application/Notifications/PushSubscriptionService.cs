using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Notifications;

namespace TeacherOS.Application.Notifications;

/// <summary><see cref="PublicKey"/> is what the browser subscribes with; null while the
/// server has no VAPID keys, which the UI reads as "hide the push controls".</summary>
public sealed record PushConfigDto(bool Enabled, string? PublicKey);

public sealed record PushSubscriptionKeys(string P256dh, string Auth);

/// <summary>The browser's own <c>PushSubscription.toJSON()</c> shape, posted as-is.</summary>
public sealed record PushSubscribeRequest(string Endpoint, PushSubscriptionKeys Keys);

public sealed record PushUnsubscribeRequest(string Endpoint);

/// <summary>
/// Which devices get Web Push for which account. The browser owns the subscription; this
/// only records where to deliver. Registering is idempotent and re-points a device at
/// whoever is signed in on it now, so calling it on every app start is the intended use.
/// </summary>
public interface IPushSubscriptionService
{
    PushConfigDto GetConfig();
    Task SubscribeAsync(PushSubscribeRequest request, CancellationToken ct = default);

    /// <summary>Removes a device by its endpoint alone — no caller identity involved, so it
    /// still works at sign-out after the access token has expired.</summary>
    Task UnsubscribeAsync(PushUnsubscribeRequest request, CancellationToken ct = default);
}

public sealed class PushSubscriptionService(
    IRepository<PushSubscription> subscriptions,
    IWebPushSender sender,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<PushSubscribeRequest> subscribeValidator) : IPushSubscriptionService
{
    /// <summary>A person has a handful of devices. The cap stops one account from parking
    /// thousands of endpoints here and turning every notification into a request flood.</summary>
    public const int MaxDevicesPerUser = 10;

    public PushConfigDto GetConfig() => new(sender.IsConfigured, sender.PublicKey);

    public async Task SubscribeAsync(PushSubscribeRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        await subscribeValidator.ValidateAndThrowAsync(request, ct);

        var endpoint = request.Endpoint.Trim();
        var hash = HashEndpoint(endpoint);
        var p256dh = request.Keys.P256dh.Trim();
        var auth = request.Keys.Auth.Trim();

        var existing = await subscriptions.Query().FirstOrDefaultAsync(s => s.EndpointHash == hash, ct);
        if (existing is not null)
        {
            // Same device, possibly a different person signed in on it now, or rotated keys.
            existing.UserId = userId;
            existing.P256dh = p256dh;
            existing.Auth = auth;
        }
        else
        {
            var mine = await subscriptions.Query()
                .Where(s => s.UserId == userId)
                .OrderBy(s => s.CreatedAtUtc)
                .ToListAsync(ct);
            foreach (var oldest in mine.Take(Math.Max(0, mine.Count - MaxDevicesPerUser + 1)))
                subscriptions.Remove(oldest);

            await subscriptions.AddAsync(new PushSubscription
            {
                UserId = userId,
                Endpoint = endpoint,
                EndpointHash = hash,
                P256dh = p256dh,
                Auth = auth,
                CreatedAtUtc = clock.UtcNow
            }, ct);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two tabs of the same browser registered at once and the unique endpoint index
            // picked a winner. The row that landed is the same device — nothing left to do.
            unitOfWork.DiscardChanges();
        }
    }

    public async Task UnsubscribeAsync(PushUnsubscribeRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Endpoint)) return;

        var hash = HashEndpoint(request.Endpoint.Trim());
        var existing = await subscriptions.Query().FirstOrDefaultAsync(s => s.EndpointHash == hash, ct);
        if (existing is null) return;

        subscriptions.Remove(existing);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public static string HashEndpoint(string endpoint) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
}

public sealed class PushSubscribeRequestValidator : AbstractValidator<PushSubscribeRequest>
{
    /// <summary>
    /// The push services browsers actually use (Chrome/Edge/Samsung/Opera → Google, Safari →
    /// Apple, Firefox → Mozilla, Edge → Microsoft). The server POSTs to whatever endpoint is
    /// stored, so an open list would let any signed-in account aim those requests at an
    /// arbitrary host. A browser on a service not listed here is refused, not mis-sent.
    /// </summary>
    private static readonly string[] PushServiceHosts =
    [
        "fcm.googleapis.com",
        "push.apple.com",
        "push.services.mozilla.com",
        "notify.windows.com"
    ];

    public PushSubscribeRequestValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(2000)
            .Must(IsKnownPushService).WithMessage(_ => ValidationMessages.L(
                "This browser's notification service is not supported.",
                "خدمة الإشعارات في هذا المتصفح غير مدعومة."));
        RuleFor(x => x.Keys).NotNull();
        When(x => x.Keys is not null, () =>
        {
            // An uncompressed P-256 point and a 16-byte secret; anything else cannot be encrypted to.
            RuleFor(x => x.Keys.P256dh).Must(key => DecodedLength(key) == 65).WithMessage(_ => InvalidKeys());
            RuleFor(x => x.Keys.Auth).Must(key => DecodedLength(key) == 16).WithMessage(_ => InvalidKeys());
        });
    }

    private static string InvalidKeys() => ValidationMessages.L(
        "The notification subscription is incomplete. Turn notifications off and on again.",
        "اشتراك الإشعارات غير مكتمل. أوقف الإشعارات ثم شغّلها من جديد.");

    private static bool IsKnownPushService(string? endpoint) =>
        Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && PushServiceHosts.Any(host =>
            uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));

    private static int DecodedLength(string? base64Url)
    {
        if (string.IsNullOrWhiteSpace(base64Url)) return -1;
        var base64 = base64Url.Trim().TrimEnd('=').Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        var buffer = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, buffer, out var written) ? written : -1;
    }
}
