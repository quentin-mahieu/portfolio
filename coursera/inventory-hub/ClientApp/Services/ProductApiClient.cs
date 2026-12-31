using System.Net.Http;
using System.Text.Json;
using ClientApp.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ClientApp.Services;

/// <summary>
/// Typed HTTP client for the InventoryHub API.
/// It centralizes the API route, JSON options, error handling and two performance optimizations:
/// a short-lived in-memory cache that avoids repeated calls when the user navigates between pages,
/// and request de-duplication so concurrent callers share a single in-flight HTTP request.
/// </summary>
public sealed class ProductApiClient
{
    /// <summary>The single route the product list is exposed on (see ServerApp/Endpoints/ProductEndpoints.cs).</summary>
    public const string ProductListRoute = "api/productlist";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ILogger<ProductApiClient> _logger;
    private readonly TimeSpan _cacheTtl;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IReadOnlyList<Product>? _cachedProducts;
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private Task<IReadOnlyList<Product>>? _inFlight;

    public ProductApiClient(HttpClient http, IConfiguration configuration, ILogger<ProductApiClient> logger)
    {
        _http = http;
        _logger = logger;

        // TTL is configurable from wwwroot/appsettings.json ("ClientCache:ProductsTtlSeconds").
        var ttlSeconds = configuration.GetValue("ClientCache:ProductsTtlSeconds", 30);
        _cacheTtl = TimeSpan.FromSeconds(ttlSeconds > 0 ? ttlSeconds : 30);
    }

    /// <summary>Number of HTTP requests this client has sent for the product list. Useful when profiling.</summary>
    public int ApiRequestCount { get; private set; }

    /// <summary>
    /// Returns the product list. A cached response younger than the configured TTL is reused unless
    /// <paramref name="forceRefresh"/> is true. If a request is already in flight, the caller waits for
    /// that request instead of starting a duplicate one.
    /// </summary>
    /// <exception cref="ApiException">The API failed, timed out or returned invalid data.</exception>
    public async Task<IReadOnlyList<Product>> GetProductsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        Task<IReadOnlyList<Product>> request;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh && _cachedProducts is not null && DateTimeOffset.UtcNow - _cachedAt < _cacheTtl)
            {
                _logger.LogDebug("Serving {Count} product(s) from the client cache.", _cachedProducts.Count);
                return _cachedProducts;
            }

            if (!forceRefresh && _inFlight is not null)
            {
                _logger.LogDebug("A product list request is already in flight; joining it instead of sending another.");
                request = _inFlight;
            }
            else
            {
                request = FetchProductsAsync(cancellationToken);
                _inFlight = request;
            }
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            var products = await request;
            await CompleteRequestAsync(request, products, succeeded: true);
            return products;
        }
        catch
        {
            await CompleteRequestAsync(request, products: null, succeeded: false);
            throw;
        }
    }

    /// <summary>Drops the cached product list so the next call goes to the API.</summary>
    public void InvalidateCache()
    {
        _cachedProducts = null;
        _cachedAt = DateTimeOffset.MinValue;
        _logger.LogDebug("Client product cache invalidated.");
    }

    private async Task CompleteRequestAsync(Task<IReadOnlyList<Product>> request, IReadOnlyList<Product>? products, bool succeeded)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            // Only the caller that owns the current in-flight slot clears it; a forced refresh may have
            // replaced it while this request was running.
            if (ReferenceEquals(_inFlight, request))
            {
                _inFlight = null;
            }

            if (succeeded && products is not null)
            {
                _cachedProducts = products;
                _cachedAt = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<Product>> FetchProductsAsync(CancellationToken cancellationToken)
    {
        ApiRequestCount++;
        _logger.LogInformation("GET {Route}", ProductListRoute);

        try
        {
            using var response = await _http.GetAsync(ProductListRoute, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var detail = await ReadProblemAsync(response, cancellationToken);
                _logger.LogWarning(
                    "GET {Route} failed with status {StatusCode} ({Reason}). {Detail}",
                    ProductListRoute,
                    (int)response.StatusCode,
                    response.ReasonPhrase,
                    detail);

                var message = $"The inventory service answered with an error ({(int)response.StatusCode} {response.ReasonPhrase}).";
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    message = $"{message} {detail}";
                }

                throw new ApiException(message.Trim());
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var products = await JsonSerializer.DeserializeAsync<List<Product>>(stream, JsonOptions, cancellationToken);

            if (products is null)
            {
                throw new ApiException("The inventory service returned an empty response instead of a product list.");
            }

            // Defensive clean-up: ignore null entries and duplicate ids so the UI never renders twice
            // the same product, then expose the list as read-only.
            return products
                .Where(product => product is not null)
                .DistinctBy(product => product.Id)
                .ToList()
                .AsReadOnly();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The HttpClient timeout elapsed: the request was cancelled by the client itself, not by the caller.
            _logger.LogWarning("GET {Route} timed out after {Timeout}.", ProductListRoute, _http.Timeout);
            throw new ApiException("The inventory service did not answer in time. Check that the API is running, then try again.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "GET {Route} could not reach the inventory API.", ProductListRoute);
            throw new ApiException("The inventory service is unreachable. Check that the API is running, then try again.", ex);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "GET {Route} returned malformed JSON.", ProductListRoute);
            throw new ApiException("The inventory service returned data in an unexpected format (malformed JSON).", ex);
        }
    }

    /// <summary>Extracts title and detail from an RFC 7807 ProblemDetails body, tolerating empty or non-JSON bodies.</summary>
    private static async Task<string> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            var title = root.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
                ? titleElement.GetString()
                : null;
            var detail = root.TryGetProperty("detail", out var detailElement) && detailElement.ValueKind == JsonValueKind.String
                ? detailElement.GetString()
                : null;

            return string.Join(" ", new[] { title, detail }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or NotSupportedException or IOException)
        {
            return string.Empty;
        }
    }
}
