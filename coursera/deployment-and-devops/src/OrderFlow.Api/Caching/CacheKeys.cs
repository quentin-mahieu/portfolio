namespace OrderFlow.Api.Caching;

public static class CacheKeys
{
    public const string CatalogVersion = "catalog:version";

    public const string OrderStats = "orders:stats:v1";

    public static string Product(int productId) => $"catalog:product:{productId}";

    public static string CatalogPage(long version, string? category, string? search, int page, int pageSize)
    {
        var normalizedCategory = string.IsNullOrWhiteSpace(category) ? "all" : category.Trim().ToLowerInvariant();
        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? "-" : search.Trim().ToLowerInvariant();
        return $"catalog:page:v{version}:{normalizedCategory}:{normalizedSearch}:{page}:{pageSize}";
    }
}
