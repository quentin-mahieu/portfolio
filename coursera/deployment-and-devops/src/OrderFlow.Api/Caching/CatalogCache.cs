using Microsoft.Extensions.Options;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Options;

namespace OrderFlow.Api.Caching;

/// <summary>
/// Read-through cache for the product catalogue. Pages are versioned: publishing a new version
/// invalidates every catalogue page at once without scanning or deleting individual keys.
/// </summary>
public interface ICatalogCache
{
    Task<PagedResult<ProductDto>> GetPageAsync(
        string? category,
        string? search,
        int page,
        int pageSize,
        Func<CancellationToken, Task<PagedResult<ProductDto>>> factory,
        CancellationToken cancellationToken = default);

    Task<ProductDto?> GetProductAsync(int productId, Func<CancellationToken, Task<ProductDto?>> factory, CancellationToken cancellationToken = default);

    /// <summary>Removes the product entry (when given) and publishes a new catalogue version.</summary>
    Task InvalidateAsync(int? productId = null, CancellationToken cancellationToken = default);
}

public sealed class CatalogCache : ICatalogCache
{
    private readonly ICacheService _cache;
    private readonly CacheOptions _options;

    public CatalogCache(ICacheService cache, IOptions<CacheOptions> options)
    {
        _cache = cache;
        _options = options.Value;
    }

    public async Task<PagedResult<ProductDto>> GetPageAsync(
        string? category,
        string? search,
        int page,
        int pageSize,
        Func<CancellationToken, Task<PagedResult<ProductDto>>> factory,
        CancellationToken cancellationToken = default)
    {
        var version = await GetVersionAsync(cancellationToken).ConfigureAwait(false);
        var key = CacheKeys.CatalogPage(version, category, search, page, pageSize);
        return await _cache.GetOrCreateAsync(key, TimeSpan.FromSeconds(_options.CatalogPageSeconds), factory, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProductDto?> GetProductAsync(int productId, Func<CancellationToken, Task<ProductDto?>> factory, CancellationToken cancellationToken = default)
    {
        var key = CacheKeys.Product(productId);
        var cached = await _cache.GetAsync<ProductDto>(key, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        var product = await factory(cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            // Negative results are not cached: an unknown id is answered from the database (404 path).
            return null;
        }

        await _cache.SetAsync(key, product, TimeSpan.FromSeconds(_options.CatalogItemSeconds), cancellationToken).ConfigureAwait(false);
        return product;
    }

    public async Task InvalidateAsync(int? productId = null, CancellationToken cancellationToken = default)
    {
        if (productId.HasValue)
        {
            await _cache.RemoveAsync(CacheKeys.Product(productId.Value), cancellationToken).ConfigureAwait(false);
        }

        // Publishing a new version makes every existing page key unreachable; they expire on their own TTL.
        var newVersion = Guid.NewGuid().ToString("N");
        await _cache.SetAsync(CacheKeys.CatalogVersion, newVersion, TimeSpan.FromDays(7), cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> GetVersionAsync(CancellationToken cancellationToken)
    {
        var version = await _cache.GetAsync<string>(CacheKeys.CatalogVersion, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(version))
        {
            return version;
        }

        var created = await _cache.GetOrCreateAsync(
            CacheKeys.CatalogVersion,
            TimeSpan.FromDays(7),
            _ => Task.FromResult(Guid.NewGuid().ToString("N")),
            cancellationToken).ConfigureAwait(false);
        return created;
    }
}
