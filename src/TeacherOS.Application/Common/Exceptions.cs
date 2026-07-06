namespace TeacherOS.Application.Common;

/// <summary>Requested resource does not exist (or is outside the caller's tenant). Maps to 404.</summary>
public class NotFoundException(string resource, object key)
    : Exception($"{resource} with id '{key}' was not found.");

/// <summary>Request conflicts with current state (e.g. duplicate email). Maps to 409.</summary>
public class ConflictException(string message) : Exception(message);

/// <summary>Authenticated but not allowed to perform the operation. Maps to 403.</summary>
public class ForbiddenAccessException(string message = "You are not allowed to perform this operation.")
    : Exception(message);

/// <summary>Invalid credentials or invalid/expired tokens. Maps to 401.</summary>
public class AuthenticationFailedException(string message = "Invalid credentials.") : Exception(message);
