using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Blocks API traffic when the configured serial number is missing, forged, or past its
/// 3-month validity. Health checks, API docs and the license-status endpoint stay
/// reachable so operators can diagnose and renew.
/// </summary>
public sealed class LicenseEnforcementMiddleware(RequestDelegate next, ILicenseService licenseService)
{
    private static readonly string[] ExemptPrefixes =
    [
        "/health",
        "/openapi",
        "/swagger",
        "/api/v1/license"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (ExemptPrefixes.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            await next(context);
            return;
        }

        var status = licenseService.GetStatus();
        if (!status.IsValid)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Application license is invalid.",
                Detail = status.FailureReason,
                Type = "https://teacheros.dev/errors/license-invalid"
            };
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(problem);
            return;
        }

        // Give clients an early renewal signal during the last two weeks of validity.
        if (status.DaysRemaining <= 14)
            context.Response.Headers["X-License-Days-Remaining"] = status.DaysRemaining.ToString();

        await next(context);
    }
}
