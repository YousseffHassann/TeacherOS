namespace TeacherOS.Application.Common;

/// <summary>Requested resource does not exist (or is outside the caller's tenant). Maps to 404.</summary>
public class NotFoundException(string resource, object key)
    : Exception(ValidationMessages.L(
        $"{resource} with id '{key}' was not found.",
        $"لم يتم العثور على {ValidationMessages.ResourceName(resource)} بالمعرّف '{key}'."));

/// <summary>Request conflicts with current state (e.g. duplicate email). Maps to 409.</summary>
public class ConflictException(string message) : Exception(message);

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
