using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Central exception-to-ProblemDetails mapping. Application exceptions become typed
/// 4xx responses; anything else becomes an opaque 500 (no internals leak to clients).
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            ValidationException validation => new ValidationProblemDetails(
                validation.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more validation errors occurred."
            },
            NotFoundException notFound => Problem(StatusCodes.Status404NotFound, "Resource not found.", notFound.Message),
            ConflictException conflict => Problem(StatusCodes.Status409Conflict, "Conflict.", conflict.Message),
            ForbiddenAccessException forbidden => Problem(StatusCodes.Status403Forbidden, "Forbidden.", forbidden.Message),
            AuthenticationFailedException authFailed => Problem(StatusCodes.Status401Unauthorized, "Authentication failed.", authFailed.Message),
            _ => Problem(StatusCodes.Status500InternalServerError, "An unexpected error occurred.",
                "The request could not be processed. Try again or contact support.")
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = problem.Status!.Value;
        // Serialize as the runtime type so ValidationProblemDetails keeps its `errors` payload.
        await httpContext.Response.WriteAsJsonAsync<object>(problem, cancellationToken);
        return true;
    }

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new() { Status = status, Title = title, Detail = detail };
}
