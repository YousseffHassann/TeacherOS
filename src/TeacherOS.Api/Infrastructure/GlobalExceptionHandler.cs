using System.Security.Cryptography;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Abstractions;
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
                Title = ValidationMessages.L(
                    "One or more validation errors occurred.",
                    "توجد أخطاء في البيانات المدخلة.")
            },
            NotFoundException notFound => Problem(StatusCodes.Status404NotFound,
                ValidationMessages.L("Resource not found.", "العنصر غير موجود."), notFound.Message),
            ConflictException conflict => Problem(StatusCodes.Status409Conflict,
                ValidationMessages.L("Conflict.", "تعارض في البيانات."), conflict.Message),
            // The AI provider's usage quota is spent (e.g. a daily token cap). A clean 429 with a
            // "try again later" message, not an opaque 500 with the raw provider error blob.
            AiQuotaExceededException quota => Problem(StatusCodes.Status429TooManyRequests,
                ValidationMessages.L("AI service busy.", "خدمة الذكاء الاصطناعي مشغولة."), quota.Message),
            ForbiddenAccessException forbidden => Problem(StatusCodes.Status403Forbidden,
                ValidationMessages.L("Forbidden.", "غير مسموح."), forbidden.Message),
            AuthenticationFailedException authFailed => Problem(StatusCodes.Status401Unauthorized,
                ValidationMessages.L("Authentication failed.", "فشل تسجيل الدخول."), authFailed.Message),
            // The payment gateway rejected the request or was unreachable — surface the reason
            // (already payer-safe, e.g. "rejected the request (400)") instead of an opaque 500.
            PaymentGatewayException gateway => Problem(StatusCodes.Status502BadGateway,
                ValidationMessages.L("Payment gateway error.", "خطأ في بوابة الدفع."), gateway.Message),
            // A stored secret could not be decrypted — almost always a master-key mismatch between
            // when the credentials were saved and now. Tell the center exactly how to recover.
            CryptographicException => Problem(StatusCodes.Status409Conflict,
                ValidationMessages.L("Payment configuration error.", "خطأ في إعداد الدفع."),
                ValidationMessages.L(
                    "The saved payment credentials could not be read (encryption key mismatch). Please re-enter them in Settings → Online payments.",
                    "تعذّرت قراءة بيانات الدفع المحفوظة (عدم تطابق مفتاح التشفير). يرجى إعادة إدخالها من الإعدادات ← الدفع الإلكتروني.")),
            _ => Problem(StatusCodes.Status500InternalServerError,
                ValidationMessages.L("An unexpected error occurred.", "حدث خطأ غير متوقع."),
                ValidationMessages.L(
                    "The request could not be processed. Try again or contact support.",
                    "تعذّرت معالجة الطلب. حاول مجددًا أو تواصل مع الدعم."))
        };

        if (problem.Status >= StatusCodes.Status500InternalServerError)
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
