using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// 60-second cache over "when does this tenant's subscription end", so the enforcement gate
/// costs a dictionary lookup per request instead of a database round trip. Payments and price
/// changes invalidate their tenant's entry, so an unblock is immediate.
/// </summary>
public sealed class MemorySubscriptionStatusCache(
    IMemoryCache cache, IServiceScopeFactory scopeFactory) : ISubscriptionStatusCache
{
    private static string Key(Guid tenantId) => $"platform-sub:{tenantId}";

    public async Task<DateTime?> GetSubscribedUntilAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(tenantId), out DateTime? cached)) return cached;

        // Own scope: the cache is a singleton, and the caller's scope may not have a DbContext.
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var subscribedUntil = await db.Tenants
            .Where(t => t.Id == tenantId)
            .Select(t => t.SubscribedUntilUtc)
            .FirstOrDefaultAsync(ct);

        cache.Set(Key(tenantId), subscribedUntil, TimeSpan.FromSeconds(60));
        return subscribedUntil;
    }

    public void Invalidate(Guid tenantId) => cache.Remove(Key(tenantId));
}

/// <summary>
/// The monthly-subscription gate (replaced the serial-license gate): every authenticated request
/// from a tenant's users is rejected with 402 once the paid period AND the grace window are over.
/// Runs after authentication because the tenant comes from the caller's claims. Anonymous traffic
/// (login, Paymob webhooks, SPA assets) passes untouched — login must keep working so the teacher
/// can reach the billing screen, and auth/billing endpoints stay exempt for the same reason.
/// </summary>
public sealed class SubscriptionEnforcementMiddleware(RequestDelegate next)
{
    private static readonly string[] ExemptPrefixes =
    [
        "/api/v1/auth",
        "/api/v1/billing",
        "/health",
        "/openapi",
        "/swagger"
    ];

    public async Task InvokeAsync(
        HttpContext context,
        ISubscriptionStatusCache statusCache,
        IOptions<PlatformBillingOptions> options,
        IClock clock)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true
            || user.IsInRole(RoleNames.PlatformAdmin)
            || !Guid.TryParse(user.FindFirst(AppClaimTypes.TenantId)?.Value, out var tenantId)
            || ExemptPrefixes.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            await next(context);
            return;
        }

        var subscribedUntil = await statusCache.GetSubscribedUntilAsync(tenantId, context.RequestAborted);
        var state = PlatformBillingService.ComputeState(subscribedUntil, clock.UtcNow, options.Value.GraceDays);

        if (state.State == "Expired")
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status402PaymentRequired,
                Title = "Subscription expired.",
                Detail = ValidationMessages.L(
                    "This center's TeacherOS subscription has expired. Renew it to continue.",
                    "انتهى اشتراك هذا السنتر في TeacherOS. جدّد الاشتراك للمتابعة."),
                Type = "https://teacheros.dev/errors/subscription-expired"
            };
            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(problem);
            return;
        }

        // Renewal signals for the SPA banner: days left near the end, grace days once past it.
        if (state.State == "Grace" && state.GraceEndsUtc is { } graceEnds)
        {
            var graceLeft = Math.Max(0, (int)Math.Ceiling((graceEnds - clock.UtcNow).TotalDays));
            context.Response.Headers["X-Subscription-Grace-Days-Left"] = graceLeft.ToString();
        }
        else if (state.DaysRemaining <= 14)
        {
            context.Response.Headers["X-Subscription-Days-Remaining"] = state.DaysRemaining.ToString();
        }

        await next(context);
    }
}
