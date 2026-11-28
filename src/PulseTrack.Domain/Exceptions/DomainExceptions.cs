namespace PulseTrack.Domain.Exceptions;

public abstract class DomainException(string errorCode, string message, int statusCode) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string resource, object key)
    : DomainException("resource.not_found", $"{resource} '{key}' was not found.", 404);

public sealed class ConflictException(string errorCode, string message)
    : DomainException(errorCode, message, 409);

public sealed class BusinessRuleValidationException(string errorCode, string message)
    : DomainException(errorCode, message, 422);
