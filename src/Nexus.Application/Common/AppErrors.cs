namespace Nexus.Application.Common;

/// <summary>Base for errors the API turns into ProblemDetails responses.</summary>
public abstract class AppException(string message) : Exception(message)
{
    public abstract int StatusCode { get; }
    public abstract string Title { get; }
}

public sealed class NotFoundException(string what) : AppException($"{what} was not found.")
{
    public override int StatusCode => 404;
    public override string Title => "Not found";
}

public sealed class ForbiddenException(string message) : AppException(message)
{
    public override int StatusCode => 403;
    public override string Title => "Forbidden";
}

public sealed class ConflictException(string message) : AppException(message)
{
    public override int StatusCode => 409;
    public override string Title => "Conflict";
}

public sealed class UnauthorizedException(string message) : AppException(message)
{
    public override int StatusCode => 401;
    public override string Title => "Unauthorized";
}

/// <summary>The request was understood but its content is invalid.</summary>
public sealed class ValidationException : AppException
{
    public ValidationException(IDictionary<string, string[]> errors)
        : base("One or more fields are invalid.")
    {
        Errors = new Dictionary<string, string[]>(errors);
    }

    public ValidationException(string field, string error)
        : this(new Dictionary<string, string[]> { [field] = [error] })
    {
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
    public override int StatusCode => 400;
    public override string Title => "Validation failed";
}

/// <summary>An external provider (Zernio, R2, Resend) failed.</summary>
public sealed class ProviderException(string provider, string message, bool retryable = false, Exception? inner = null)
    : Exception($"{provider}: {message}", inner)
{
    public string Provider { get; } = provider;
    public bool Retryable { get; } = retryable;
}
