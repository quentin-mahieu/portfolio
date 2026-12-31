using UserApi.Exceptions;

namespace UserApi.Middleware;

/// <summary>
/// Global error-handling middleware: catches exceptions that escape the controllers and
/// turns them into RFC 7807 ProblemDetails JSON responses instead of HTML error pages
/// or stack traces:
///   NotFoundException  -> 404 Not Found
///   ConflictException  -> 409 Conflict
///   any other exception -> 500 Internal Server Error (details are logged, not returned)
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (NotFoundException exception)
        {
            _logger.LogWarning("Resource not found: {Message}", exception.Message);
            await WriteProblemAsync(context, StatusCodes.Status404NotFound, "Resource not found", exception.Message);
        }
        catch (ConflictException exception)
        {
            _logger.LogWarning("Conflict: {Message}", exception.Message);
            await WriteProblemAsync(context, StatusCodes.Status409Conflict, "Conflict", exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Unhandled exception while processing {Method} {Path}.",
                context.Request.Method,
                context.Request.Path);

            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "Internal server error",
                "An unexpected error occurred. Check the server logs using the X-Request-Id response header.");
        }
    }

    private static Task WriteProblemAsync(HttpContext context, int statusCode, string title, string detail)
    {
        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        return Results.Problem(
                statusCode: statusCode,
                title: title,
                detail: detail,
                instance: context.Request.Path.Value)
            .ExecuteAsync(context);
    }
}
