namespace TeacherOS.Application.Common;

/// <summary>Requested resource does not exist (or is outside the caller's tenant). Maps to 404.</summary>
public class NotFoundException(string resource, object key)
    : Exception(ValidationMessages.L(
        $"{resource} with id '{key}' was not found.",
        $"لم يتم العثور على {ValidationMessages.ResourceName(resource)} بالمعرّف '{key}'."));

/// <summary>Request conflicts with current state (e.g. duplicate email). Maps to 409.</summary>
public class ConflictException(string message) : Exception(message);

/// <summary>The AI provider's usage quota is exhausted (e.g. a daily token limit). Distinct
/// from a transient per-minute rate limit: retrying now won't help, so callers fail fast and
/// surface a clear "try again later" message instead of the raw provider error. Maps to 429.</summary>
public class AiQuotaExceededException : Exception
{
    public AiQuotaExceededException()
        : base(ValidationMessages.L(
            "The AI service has reached its usage limit for now. Please try again later.",
            "وصلت خدمة الذكاء الاصطناعي إلى حد الاستخدام الحالي. يُرجى المحاولة لاحقًا."))
    {
    }
}

/// <summary>Authenticated but not allowed to perform the operation. Maps to 403.</summary>
public class ForbiddenAccessException : Exception
{
    public ForbiddenAccessException()
        : base(ValidationMessages.L(
            "You are not allowed to perform this operation.",
            "غير مسموح لك بتنفيذ هذه العملية."))
    {
    }

    public ForbiddenAccessException(string message) : base(message)
    {
    }
}

/// <summary>Invalid credentials or invalid/expired tokens. Maps to 401.</summary>
public class AuthenticationFailedException : Exception
{
    public AuthenticationFailedException()
        : base(ValidationMessages.L("Invalid credentials.", "بيانات الدخول غير صحيحة."))
    {
    }

    public AuthenticationFailedException(string message) : base(message)
    {
    }
}
