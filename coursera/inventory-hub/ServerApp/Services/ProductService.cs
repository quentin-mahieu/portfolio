using Microsoft.Extensions.Caching.Memory;
using ServerApp.Data;
using ServerApp.Models;

namespace ServerApp.Services;

/// <summary>
/// Application service with a read-through cache in front of <see cref="InventoryStore"/>.
/// Cache entries are keyed by a version counter that is incremented on every write, so a
/// mutation can never serve stale data even though IMemoryCache has no "clear all" operation;
/// old entries simply expire after their TTL.
/// </summary>
public sealed class ProductService
{
    private readonly InventoryStore _store;
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _ttl;
    private long _version;

    public ProductService(InventoryStore store, IMemoryCache cache, IConfiguration configuration)
    {
        _store = store;
        _cache = cache;
        var seconds = configuration.GetValue<int?>("Cache:ProductsTtlSeconds") ?? 60;
        _ttl = TimeSpan.FromSeconds(Math.Max(1, seconds));
    }

    /// <summary>Monotonic version of the inventory; exposed so responses can carry an ETag.</summary>
    public long Version => Interlocked.Read(ref _version);

    public IReadOnlyList<Category> GetCategories() => _store.GetCategories();

    public IReadOnlyList<ProductResponse> GetProducts(int? categoryId = null, bool inStockOnly = false)
    {
        var version = Version;
        var key = $"products:v{version}:cat{categoryId?.ToString() ?? "all"}:stock{(inStockOnly ? 1 : 0)}";

        if (_cache.TryGetValue(key, out IReadOnlyList<ProductResponse>? cached) && cached is not null)
        {
            return cached;
        }

        var fresh = Query(categoryId, inStockOnly);
        _cache.Set(key, fresh, _ttl);
        return fresh;
    }

    public ProductResponse? GetProduct(int id)
    {
        var product = _store.GetProduct(id);
        var category = product is null ? null : _store.FindCategory(product.CategoryId);
        return product is null || category is null ? null : product.ToResponse(category);
    }

    public ProductResponse Create(ProductRequest request)
    {
        var created = _store.Add(request);
        Invalidate();
        var category = _store.FindCategory(created.CategoryId)!;
        return created.ToResponse(category);
    }

    public ProductResponse? Update(int id, ProductRequest request)
    {
        if (!_store.Update(id, request))
        {
            return null;
        }

        Invalidate();
        var category = _store.FindCategory(request.CategoryId)!;
        return _store.GetProduct(id)!.ToResponse(category);
    }

    public bool Delete(int id)
    {
        if (!_store.Delete(id))
        {
            return false;
        }

        Invalidate();
        return true;
    }

    // Why: project the store directly on cache misses - this is the only place that builds
    // ProductResponse objects for lists, and the nested category is looked up once per category.
    private IReadOnlyList<ProductResponse> Query(int? categoryId, bool inStockOnly)
    {
        var categories = _store.GetCategories().ToDictionary(c => c.Id);
        return _store.GetProducts()
            .Where(p => categoryId is null || p.CategoryId == categoryId)
            .Where(p => !inStockOnly || p.Stock > 0)
            .Select(p => p.ToResponse(categories[p.CategoryId]))
            .ToList();
    }

    private void Invalidate() => Interlocked.Increment(ref _version);
}
