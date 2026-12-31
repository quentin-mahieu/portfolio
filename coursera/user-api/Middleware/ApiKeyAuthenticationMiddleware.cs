using System.Security.Cryptography;
using System.Text;

namespace UserApi.Middleware;

/// <summary>
/// Authentication middleware for the /api endpoints: every request must carry the
/// X-Api-Key header and its value must match the key configured on the server.
/// The expected key is read from configuration key "ApiKey:Value", which is supplied at
/// run time (environment variable ApiKey__Value or .NET user-secrets) and is never
/// stored in the repository.
/// The comparison is constant-time to avoid timing attacks.
/// </summary>
public class ApiKeyAuthenticationMiddleware
{
    public const string ApiKeyHeaderName = "X-Api-Key";

    private readonly RequestDelegate _next;
    private readonly ILogger<ApiKeyAuthenticationMiddleware> _logger;
    private readonly string _expectedApiKey;

    public ApiKeyAuthenticationMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<ApiKeyAuthenticationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
        _expectedApiKey = configuration["ApiKey:Value"] ?? string.Empty;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (string.IsNullOrWhiteSpace(_expectedApiKey))
        {
            _logger.LogError(
                "ApiKey:Value is not configured. Set the environment variable ApiKey__Value " +
                "or run: dotnet user-secrets set \"ApiKey:Value\" \"<your-key>\"");
            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "Server configuration error",
                "The API key is not configured on the server.");
            return;
        }

        if (!context.Request.Headers.TryGetValue(ApiKeyHeaderName, out var providedValues)
            || string.IsNullOrWhiteSpace(providedValues.ToString()))
        {
            _logger.LogWarning(
                "Rejected {Method} {Path}: missing {Header} header.",
                context.Request.Method,
                context.Request.Path,
                ApiKeyHeaderName);
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Missing API key",
                $"The {ApiKeyHeaderName} header is required to call this endpoint.");
            return;
        }

        if (!FixedTimeEquals(providedValues.ToString(), _expectedApiKey))
        {
            _logger.LogWarning(
                "Rejected {Method} {Path}: invalid API key.",
                context.Request.Method,
                context.Request.Path);
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Invalid API key",
                "The supplied API key is not valid.");
            return;
        }

        await _next(context);
    }

    private static bool FixedTimeEquals(string provided, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(expected));

    private static Task WriteProblemAsync(HttpContext context, int statusCode, string title, string detail) =>
        Results.Problem(
                statusCode: statusCode,
                title: title,
                detail: detail,
                instance: context.Request.Path.Value)
            .ExecuteAsync(context);
}
