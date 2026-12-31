namespace UserApi.Exceptions;

/// <summary>Thrown when a request conflicts with the current state of a resource (for example a duplicate e-mail).</summary>
/// <remarks>Mapped to HTTP 409 by <see cref="UserApi.Middleware.ExceptionHandlingMiddleware"/>.</remarks>
public class ConflictException : Exception
{
    public ConflictException(string message) : base(message)
    {
    }
}
