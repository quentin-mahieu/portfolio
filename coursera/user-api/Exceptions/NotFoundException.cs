namespace UserApi.Exceptions;

/// <summary>Thrown when a requested resource (for example a user id) does not exist.</summary>
/// <remarks>Mapped to HTTP 404 by <see cref="UserApi.Middleware.ExceptionHandlingMiddleware"/>.</remarks>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message)
    {
    }
}
