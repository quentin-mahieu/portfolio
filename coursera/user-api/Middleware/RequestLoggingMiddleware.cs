using System.Diagnostics;

namespace UserApi.Middleware;

/// <summary>
/// Logging middleware: writes one structured log line per HTTP request containing the
/// method, path, query string, final status code, duration and client IP address.
/// It also echoes (or generates) an X-Request-Id header so a client can correlate a
/// response with the matching server log line. Request headers such as X-Api-Key are
/// never logged.
/// </summary>
public class RequestLoggingMiddleware
{
    private const string RequestIdHeader = "X-Request-Id";

    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;

    public RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        string requestId = context.Request.Headers[RequestIdHeader].FirstOrDefault()
            ?? Guid.NewGuid().ToString("N");

        // Registered with OnStarting so the header is still written when a later middleware
        // (for example the exception handler) resets the response before sending it.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[RequestIdHeader] = requestId;
            return Task.CompletedTask;
        });

        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();

            LogLevel level = context.Response.StatusCode >= StatusCodes.Status500InternalServerError
                ? LogLevel.Error
                : context.Response.StatusCode >= StatusCodes.Status400BadRequest
                    ? LogLevel.Warning
                    : LogLevel.Information;

            _logger.Log(
                level,
                "HTTP {Method} {Path}{Query} responded {StatusCode} in {ElapsedMs} ms " +
                "(request {RequestId}, client {ClientIp})",
                context.Request.Method,
                context.Request.Path.Value,
                context.Request.QueryString.Value,
                context.Response.StatusCode,
                stopwatch.ElapsedMilliseconds,
                requestId,
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        }
    }
}
