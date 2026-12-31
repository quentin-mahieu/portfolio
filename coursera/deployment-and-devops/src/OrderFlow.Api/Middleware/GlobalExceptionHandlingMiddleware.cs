using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Middleware;

/// <summary>
/// Translates exceptions into RFC 9110 ProblemDetails responses. Expected business failures
/// (DomainException subclasses) keep their meaning and status code; anything else becomes a
/// generic 500 without leaking stack traces, while the full exception is written to the logs with
/// the same traceId that the client receives.
/// </summary>
public sealed class GlobalExceptionHandlingMiddleware
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public GlobalExceptionHandlingMiddleware(RequestDelegate next, ILogger<GlobalExceptionHandlingMiddleware> logger, IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client disconnected before the response was sent; nothing left to write.
            _logger.LogDebug("Request {Method} {Path} was cancelled by the client", context.Request.Method, context.Request.Path);
        }
        catch (DomainException ex)
        {
            await WriteProblemAsync(context, MapStatusCode(ex), ex.Code, ex.Message, ex).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var detail = _environment.IsDevelopment()
                ? ex.Message
                : "An unexpected error occurred. Quote the traceId when contacting support.";
            await WriteProblemAsync(context, StatusCodes.Status500InternalServerError, "internal_error", detail, ex).ConfigureAwait(false);
        }
    }

    private static int MapStatusCode(DomainException exception) => exception switch
    {
        UnauthorizedException => StatusCodes.Status401Unauthorized,
        ForbiddenException => StatusCodes.Status403Forbidden,
        NotFoundException => StatusCodes.Status404NotFound,
        ConflictException => StatusCodes.Status409Conflict,
        BusinessRuleException => StatusCodes.Status400BadRequest,
        _ => StatusCodes.Status400BadRequest
    };

    private async Task WriteProblemAsync(HttpContext context, int statusCode, string code, string detail, Exception exception)
    {
        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(exception, "Unhandled exception for {Method} {Path} (traceId {TraceId})", context.Request.Method, context.Request.Path, context.TraceIdentifier);
        }
        else
        {
            _logger.LogWarning("Request {Method} {Path} rejected with {StatusCode} ({Code}): {Detail}", context.Request.Method, context.Request.Path, statusCode, code, detail);
        }

        if (context.Response.HasStarted)
        {
            _logger.LogWarning("Response for {Method} {Path} had already started; the ProblemDetails body was not written", context.Request.Method, context.Request.Path);
            return;
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = ReasonPhrase(statusCode),
            Detail = detail,
            Type = $"https://tools.ietf.org/html/rfc9110#section-15.{statusCode / 100}.{statusCode % 100}"
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, SerializerOptions), context.RequestAborted).ConfigureAwait(false);
    }

    private static string ReasonPhrase(int statusCode) => statusCode switch
    {
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        409 => "Conflict",
        429 => "Too Many Requests",
        _ => "Internal Server Error"
    };
}
