using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Caching;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Telemetry;

namespace OrderFlow.Api.Services;

public interface IProductService
{
    Task<PagedResult<ProductDto>> GetProductsAsync(string? category, string? search, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<ProductDto> GetProductAsync(int id, CancellationToken cancellationToken = default);

    Task<ProductDto> CreateAsync(ProductCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default);

    Task<ProductDto> UpdateAsync(int id, ProductUpdateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default);

    Task DeactivateAsync(int id, CurrentUserInfo caller, CancellationToken cancellationToken = default);

    Task<ProductDto> RestockAsync(int id, int quantity, CurrentUserInfo caller, CancellationToken cancellationToken = default);
}

/// <summary>Minimal caller information needed by services, decoupled from ASP.NET Core claims.</summary>
public sealed record CurrentUserInfo(int UserId, string Username);

public sealed class ProductService : IProductService
{
    private const int MaxPageSize = 100;
    private readonly AppDbContext _db;
    private readonly ICatalogCache _catalogCache;
    private readonly OrderFlowMetrics _metrics;
    private readonly ILogger<ProductService> _logger;

    public ProductService(
        AppDbContext db,
        ICatalogCache catalogCache,
        OrderFlowMetrics metrics,
        ILogger<ProductService> logger)
    {
        _db = db;
        _catalogCache = catalogCache;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<PagedResult<ProductDto>> GetProductsAsync(string? category, string? search, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        return await _catalogCache.GetPageAsync(category, search, page, pageSize, async ct =>
        {
            // Projection + AsNoTracking: only the columns of ProductDto cross the network, nothing is tracked.
            var query = _db.Products.AsNoTracking().Where(p => p.IsActive);
            if (!string.IsNullOrWhiteSpace(category))
            {
                query = query.Where(p => p.Category == category);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(p => p.Name.Contains(search) || p.Sku.Contains(search));
            }

            var totalCount = await query.CountAsync(ct).ConfigureAwait(false);
            var items = await query
                .OrderBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new ProductDto(p.Id, p.Sku, p.Name, p.Category, p.UnitPrice, p.UnitsInStock, p.ReorderLevel, p.IsActive, p.UpdatedAtUtc))
                .ToListAsync(ct)
                .ConfigureAwait(false);

            return new PagedResult<ProductDto>(items, page, pageSize, totalCount);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProductDto> GetProductAsync(int id, CancellationToken cancellationToken = default)
    {
        var product = await _catalogCache.GetProductAsync(id, async ct =>
        {
            // Compiled query: the SQL for this lookup is generated once for the whole process lifetime.
            var entity = await CompiledQueries.ActiveProductById(_db, id).ConfigureAwait(false);
            return entity is null ? null : ToDto(entity);
        }, cancellationToken).ConfigureAwait(false);

        return product ?? throw new NotFoundException("Product", id);
    }

    public async Task<ProductDto> CreateAsync(ProductCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var sku = request.Sku.Trim().ToUpperInvariant();
        if (await _db.Products.AnyAsync(p => p.Sku == sku, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException($"A product with SKU '{sku}' already exists.", "duplicate_sku");
        }

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Category = request.Category.Trim(),
            UnitPrice = request.UnitPrice,
            UnitsInStock = request.UnitsInStock,
            ReorderLevel = request.ReorderLevel,
            IsActive = true,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        _db.Products.Add(product);
        _db.AuditLogs.Add(NewAudit("Product", sku, "Created", caller.Username, $"Name={product.Name}; Price={product.UnitPrice}; Stock={product.UnitsInStock}"));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await InvalidateCatalogueAsync(product.Id, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Product {ProductId} ({Sku}) created by {User}", product.Id, product.Sku, caller.Username);
        return ToDto(product);
    }

    public async Task<ProductDto> UpdateAsync(int id, ProductUpdateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Product", id);

        product.Name = request.Name.Trim();
        product.Category = request.Category.Trim();
        product.UnitPrice = request.UnitPrice;
        product.ReorderLevel = request.ReorderLevel;
        product.IsActive = request.IsActive;
        product.UpdatedAtUtc = DateTimeOffset.UtcNow;

        _db.AuditLogs.Add(NewAudit("Product", product.Id.ToString(), "Updated", caller.Username, $"Price={product.UnitPrice}; Active={product.IsActive}"));
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The product was modified by another request. Reload it and retry.", "concurrency_conflict");
        }

        await InvalidateCatalogueAsync(product.Id, cancellationToken).ConfigureAwait(false);
        return ToDto(product);
    }

    public async Task DeactivateAsync(int id, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        // Single UPDATE statement, no entity loaded, no race between read and write.
        var affected = await _db.Products
            .Where(p => p.Id == id && p.IsActive)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.IsActive, false)
                .SetProperty(p => p.UpdatedAtUtc, now), cancellationToken)
            .ConfigureAwait(false);

        if (affected == 0)
        {
            throw new NotFoundException("Product", id);
        }

        _db.AuditLogs.Add(NewAudit("Product", id.ToString(), "Deactivated", caller.Username, null));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await InvalidateCatalogueAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProductDto> RestockAsync(int id, int quantity, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var affected = await _db.Products
            .Where(p => p.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.UnitsInStock, p => p.UnitsInStock + quantity)
                .SetProperty(p => p.UpdatedAtUtc, now), cancellationToken)
            .ConfigureAwait(false);

        if (affected == 0)
        {
            throw new NotFoundException("Product", id);
        }

        _db.AuditLogs.Add(NewAudit("Product", id.ToString(), "Restocked", caller.Username, $"Quantity={quantity}"));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await InvalidateCatalogueAsync(id, cancellationToken).ConfigureAwait(false);

        var updated = await _db.Products.AsNoTracking().FirstAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        return ToDto(updated);
    }

    private async Task InvalidateCatalogueAsync(int productId, CancellationToken cancellationToken)
    {
        await _catalogCache.InvalidateAsync(productId, cancellationToken).ConfigureAwait(false);
        _metrics.CatalogCacheInvalidated();
    }

    private static ProductDto ToDto(Product product)
        => new(product.Id, product.Sku, product.Name, product.Category, product.UnitPrice, product.UnitsInStock, product.ReorderLevel, product.IsActive, product.UpdatedAtUtc);

    private static AuditLog NewAudit(string entityType, string entityId, string action, string performedBy, string? details)
        => new()
        {
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            PerformedBy = performedBy,
            Details = details,
            PerformedAtUtc = DateTimeOffset.UtcNow
        };
}
