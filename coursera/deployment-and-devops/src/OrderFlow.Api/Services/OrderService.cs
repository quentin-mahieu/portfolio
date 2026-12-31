using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Caching;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Options;
using OrderFlow.Api.Security;
using OrderFlow.Api.Telemetry;

namespace OrderFlow.Api.Services;

public sealed record OrderQuery(int Page, int PageSize, OrderStatus? Status, int? CustomerId, string? Search);

public interface IOrderService
{
    Task<PagedResult<OrderSummaryDto>> GetOrdersAsync(OrderQuery query, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> GetOrderAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> CreateAsync(OrderCreateRequest request, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> UpdateDraftAsync(int id, OrderUpdateRequest request, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> SubmitAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> ApproveAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> ShipAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> DeliverAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderDetailDto> CancelAsync(int id, CurrentUser user, CancellationToken cancellationToken = default);

    Task<OrderStatsDto> GetStatsAsync(CurrentUser user, CancellationToken cancellationToken = default);
}

/// <summary>
/// Order lifecycle and its business rules. Every state transition is validated here, persisted in a
/// database transaction and recorded in the audit log; the rowversion column protects against two
/// concurrent requests changing the same order.
/// </summary>
public sealed class OrderService : IOrderService
{
    private const int MaxPageSize = 100;

    private readonly AppDbContext _db;
    private readonly IPricingService _pricing;
    private readonly ICatalogCache _catalogCache;
    private readonly ICacheService _cache;
    private readonly OrderOptions _options;
    private readonly CacheOptions _cacheOptions;
    private readonly OrderFlowMetrics _metrics;
    private readonly TimeProvider _time;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        AppDbContext db,
        IPricingService pricing,
        ICatalogCache catalogCache,
        ICacheService cache,
        IOptions<OrderOptions> options,
        IOptions<CacheOptions> cacheOptions,
        OrderFlowMetrics metrics,
        TimeProvider time,
        ILogger<OrderService> logger)
    {
        _db = db;
        _pricing = pricing;
        _catalogCache = catalogCache;
        _cache = cache;
        _options = options.Value;
        _cacheOptions = cacheOptions.Value;
        _metrics = metrics;
        _time = time;
        _logger = logger;
    }

    public async Task<PagedResult<OrderSummaryDto>> GetOrdersAsync(OrderQuery query, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        IQueryable<Order> orders = _db.Orders.AsNoTracking();

        if (user.IsStaff)
        {
            if (query.CustomerId.HasValue)
            {
                orders = orders.Where(o => o.CustomerId == query.CustomerId.Value);
            }
        }
        else
        {
            if (user.CustomerId is null)
            {
                throw new ForbiddenException("This account is not linked to a customer and cannot list orders.");
            }

            // Row-level filter: a Customer account only ever sees its own orders.
            var ownCustomerId = user.CustomerId.Value;
            orders = orders.Where(o => o.CustomerId == ownCustomerId);
        }

        if (query.Status.HasValue)
        {
            orders = orders.Where(o => o.Status == query.Status.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            orders = orders.Where(o => o.OrderNumber.Contains(term) || o.Customer.Name.Contains(term));
        }

        var totalCount = await orders.CountAsync(cancellationToken).ConfigureAwait(false);

        // Projection straight to the summary DTO: no entity is materialised or tracked, and the
        // line count is computed by SQL instead of loading every OrderItem.
        var items = await orders
            .OrderByDescending(o => o.CreatedAtUtc)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new OrderSummaryDto(
                o.Id,
                o.OrderNumber,
                o.CustomerId,
                o.Customer.Name,
                o.Status,
                o.TotalAmount,
                o.Items.Count,
                o.CreatedAtUtc,
                o.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new PagedResult<OrderSummaryDto>(items, page, pageSize, totalCount);
    }

    public async Task<OrderDetailDto> GetOrderAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var order = await LoadOrderAsync(id, track: false, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Order", id);
        EnsureCanView(order, user);
        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> CreateAsync(OrderCreateRequest request, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        int customerId;

        if (user.Role == UserRole.Customer)
        {
            if (user.CustomerId is null)
            {
                throw new ForbiddenException("This account is not linked to a customer.");
            }

            if (request.CustomerId.HasValue && request.CustomerId.Value != user.CustomerId.Value)
            {
                throw new ForbiddenException("Customers can only create orders for their own account.");
            }

            customerId = user.CustomerId.Value;
        }
        else
        {
            if (!request.CustomerId.HasValue)
            {
                throw new BusinessRuleException("CustomerId is required when a staff account creates an order.");
            }

            customerId = request.CustomerId.Value;
        }

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Customer", customerId);
        if (!customer.IsActive)
        {
            throw new BusinessRuleException("Orders cannot be created for an inactive customer.");
        }

        var lines = await BuildLinesAsync(request.Items, cancellationToken).ConfigureAwait(false);
        var totals = _pricing.CalculateTotals(lines.Select(l => (l.UnitPrice, l.Quantity)));

        var order = new Order
        {
            // Temporary unique value; the readable number is assigned right after the insert gives us the id.
            OrderNumber = "TMP-" + Guid.NewGuid().ToString("N")[..20],
            CustomerId = customerId,
            Status = OrderStatus.Draft,
            ShippingAddress = request.ShippingAddress,
            Notes = request.Notes,
            Subtotal = totals.Subtotal,
            TaxAmount = totals.TaxAmount,
            ShippingAmount = totals.ShippingAmount,
            TotalAmount = totals.TotalAmount,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        foreach (var line in lines)
        {
            order.Items.Add(new OrderItem
            {
                ProductId = line.ProductId,
                ProductNameSnapshot = line.ProductName,
                UnitPriceSnapshot = line.UnitPrice,
                Quantity = line.Quantity,
                LineTotal = _pricing.CalculateLineTotal(line.UnitPrice, line.Quantity)
            });
        }

        _db.Orders.Add(order);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        order.OrderNumber = $"ORD-{now:yyyy}-{order.Id:D6}";
        _db.AuditLogs.Add(NewAudit("Order", order.OrderNumber, "Created", user.Username, $"{order.Items.Count} line(s), total {order.TotalAmount:0.00}"));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _metrics.OrderCreated(order.TotalAmount);
        _logger.LogInformation("Order {OrderId} created by {User} with {LineCount} line(s)", order.Id, user.Username, order.Items.Count);

        return await GetOrderAsync(order.Id, user, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OrderDetailDto> UpdateDraftAsync(int id, OrderUpdateRequest request, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var order = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Order", id);
        EnsureCanView(order, user);

        if (order.Status != OrderStatus.Draft)
        {
            throw new BusinessRuleException("Only draft orders can be edited.");
        }

        var lines = await BuildLinesAsync(request.Items, cancellationToken).ConfigureAwait(false);
        var totals = _pricing.CalculateTotals(lines.Select(l => (l.UnitPrice, l.Quantity)));

        order.ShippingAddress = request.ShippingAddress;
        order.Notes = request.Notes;
        order.Items.Clear();
        foreach (var line in lines)
        {
            order.Items.Add(new OrderItem
            {
                ProductId = line.ProductId,
                ProductNameSnapshot = line.ProductName,
                UnitPriceSnapshot = line.UnitPrice,
                Quantity = line.Quantity,
                LineTotal = _pricing.CalculateLineTotal(line.UnitPrice, line.Quantity)
            });
        }

        order.Subtotal = totals.Subtotal;
        order.TaxAmount = totals.TaxAmount;
        order.ShippingAmount = totals.ShippingAmount;
        order.TotalAmount = totals.TotalAmount;
        order.UpdatedAtUtc = _time.GetUtcNow();

        _db.AuditLogs.Add(NewAudit("Order", order.OrderNumber, "DraftUpdated", user.Username, $"{lines.Count} line(s), total {order.TotalAmount:0.00}"));
        await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);

        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> SubmitAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var order = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Order", id);
        EnsureCanView(order, user);

        if (order.Status != OrderStatus.Draft)
        {
            throw new BusinessRuleException("Only draft orders can be submitted.");
        }

        if (order.Items.Count == 0)
        {
            throw new BusinessRuleException("An empty order cannot be submitted.");
        }

        // Availability check at submission time: informative, stock is reserved at approval.
        var productIds = order.Items.Select(i => i.ProductId).ToList();
        var stockLevels = await _db.Products
            .AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.IsActive, p.UnitsInStock })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var shortages = new List<string>();
        foreach (var item in order.Items)
        {
            var stock = stockLevels.FirstOrDefault(s => s.Id == item.ProductId);
            if (stock is null || !stock.IsActive)
            {
                shortages.Add($"{item.ProductNameSnapshot} (unavailable)");
            }
            else if (stock.UnitsInStock < item.Quantity)
            {
                shortages.Add($"{item.ProductNameSnapshot} (requested {item.Quantity}, in stock {stock.UnitsInStock})");
            }
        }

        if (shortages.Count > 0)
        {
            throw new BusinessRuleException("Insufficient stock: " + string.Join("; ", shortages));
        }

        var now = _time.GetUtcNow();
        order.Status = OrderStatus.Submitted;
        order.SubmittedAtUtc = now;
        order.UpdatedAtUtc = now;

        _db.AuditLogs.Add(NewAudit("Order", order.OrderNumber, "Submitted", user.Username, null));
        await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _metrics.OrderStatusChanged(order.Status.ToString());
        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);
        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> ApproveAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        EnsureStaff(user);

        // One transaction: every stock reservation and the status change succeed or none of them do.
        // The execution strategy retries the whole unit of work on transient SQL Server errors.
        var strategy = _db.Database.CreateExecutionStrategy();
        var order = await strategy.ExecuteAsync(async () =>
        {
            // A retry starts from a clean change tracker so nothing from the failed attempt is reused.
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var loaded = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
                ?? throw new NotFoundException("Order", id);

            if (loaded.Status != OrderStatus.Submitted)
            {
                throw new BusinessRuleException($"Only submitted orders can be approved (current status: {loaded.Status}).");
            }

            var now = _time.GetUtcNow();
            foreach (var item in loaded.Items)
            {
                var quantity = item.Quantity;

                // Conditional atomic UPDATE: the stock can never go negative, even under concurrent approvals.
                var affected = await _db.Products
                    .Where(p => p.Id == item.ProductId && p.IsActive && p.UnitsInStock >= quantity)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.UnitsInStock, p => p.UnitsInStock - quantity)
                        .SetProperty(p => p.UpdatedAtUtc, now), cancellationToken)
                    .ConfigureAwait(false);

                if (affected != 1)
                {
                    throw new ConflictException($"Insufficient stock for '{item.ProductNameSnapshot}'.", "insufficient_stock");
                }
            }

            loaded.Status = OrderStatus.Approved;
            loaded.ApprovedAtUtc = now;
            loaded.UpdatedAtUtc = now;
            _db.AuditLogs.Add(NewAudit("Order", loaded.OrderNumber, "Approved", user.Username, "Stock reserved."));

            await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return loaded;
        }).ConfigureAwait(false);

        _metrics.OrderStatusChanged(order.Status.ToString());
        await InvalidateCatalogueAndStatsAsync(order, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Order {OrderNumber} approved by {User}", order.OrderNumber, user.Username);
        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> ShipAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        EnsureStaff(user);
        var order = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Order", id);

        if (order.Status != OrderStatus.Approved)
        {
            throw new BusinessRuleException($"Only approved orders can be shipped (current status: {order.Status}).");
        }

        var now = _time.GetUtcNow();
        order.Status = OrderStatus.Shipped;
        order.ShippedAtUtc = now;
        order.UpdatedAtUtc = now;
        _db.AuditLogs.Add(NewAudit("Order", order.OrderNumber, "Shipped", user.Username, null));

        await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _metrics.OrderStatusChanged(order.Status.ToString());
        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);
        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> DeliverAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        EnsureStaff(user);
        var order = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Order", id);

        if (order.Status != OrderStatus.Shipped)
        {
            throw new BusinessRuleException($"Only shipped orders can be marked as delivered (current status: {order.Status}).");
        }

        var now = _time.GetUtcNow();
        order.Status = OrderStatus.Delivered;
        order.DeliveredAtUtc = now;
        order.UpdatedAtUtc = now;
        _db.AuditLogs.Add(NewAudit("Order", order.OrderNumber, "Delivered", user.Username, null));

        await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _metrics.OrderStatusChanged(order.Status.ToString());
        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);
        return MapToDetail(order);
    }

    public async Task<OrderDetailDto> CancelAsync(int id, CurrentUser user, CancellationToken cancellationToken = default)
    {
        EnsureCanAccessRole(user);

        var strategy = _db.Database.CreateExecutionStrategy();
        var order = await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var loaded = await LoadOrderAsync(id, track: true, cancellationToken).ConfigureAwait(false)
                ?? throw new NotFoundException("Order", id);
            EnsureCanView(loaded, user);

            if (user.Role == UserRole.Customer && loaded.Status is not (OrderStatus.Draft or OrderStatus.Submitted))
            {
                throw new ForbiddenException("Customers can only cancel draft or submitted orders.");
            }

            if (loaded.Status is not (OrderStatus.Draft or OrderStatus.Submitted or OrderStatus.Approved))
            {
                throw new BusinessRuleException($"An order in status {loaded.Status} cannot be cancelled.");
            }

            var now = _time.GetUtcNow();
            var stockWasReserved = loaded.Status == OrderStatus.Approved;

            if (stockWasReserved)
            {
                foreach (var item in loaded.Items)
                {
                    var quantity = item.Quantity;
                    await _db.Products
                        .Where(p => p.Id == item.ProductId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(p => p.UnitsInStock, p => p.UnitsInStock + quantity)
                            .SetProperty(p => p.UpdatedAtUtc, now), cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            loaded.Status = OrderStatus.Cancelled;
            loaded.CancelledAtUtc = now;
            loaded.UpdatedAtUtc = now;
            _db.AuditLogs.Add(NewAudit("Order", loaded.OrderNumber, "Cancelled", user.Username, stockWasReserved ? "Reserved stock released." : null));

            await SaveChangesWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return loaded;
        }).ConfigureAwait(false);

        _metrics.OrderStatusChanged(order.Status.ToString());
        if (stockWasReserved)
        {
            await InvalidateCatalogueAsync(order, cancellationToken).ConfigureAwait(false);
        }

        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);
        return MapToDetail(order);
    }

    public async Task<OrderStatsDto> GetStatsAsync(CurrentUser user, CancellationToken cancellationToken = default)
    {
        EnsureStaff(user);

        // Aggregates are read-heavy and tolerate a few seconds of staleness: cached for CacheOptions.OrderStatsSeconds.
        return await _cache.GetOrCreateAsync(
            CacheKeys.OrderStats,
            TimeSpan.FromSeconds(_cacheOptions.OrderStatsSeconds),
            async ct =>
            {
                var now = _time.GetUtcNow();
                var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

                var totalOrders = await _db.Orders.AsNoTracking().CountAsync(ct).ConfigureAwait(false);
                var openOrders = await _db.Orders.AsNoTracking()
                    .CountAsync(o => o.Status == OrderStatus.Submitted || o.Status == OrderStatus.Approved || o.Status == OrderStatus.Shipped, ct)
                    .ConfigureAwait(false);
                var shippedThisMonth = await _db.Orders.AsNoTracking()
                    .CountAsync(o => o.ShippedAtUtc >= monthStart, ct)
                    .ConfigureAwait(false);
                var revenue = await _db.Orders.AsNoTracking()
                    .Where(o => o.ApprovedAtUtc >= monthStart && o.Status != OrderStatus.Cancelled)
                    .SumAsync(o => (decimal?)o.TotalAmount, ct)
                    .ConfigureAwait(false) ?? 0m;

                return new OrderStatsDto(totalOrders, openOrders, shippedThisMonth, revenue);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<Order?> LoadOrderAsync(int id, bool track, CancellationToken cancellationToken)
    {
        IQueryable<Order> query = _db.Orders.Include(o => o.Customer).Include(o => o.Items);
        if (!track)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(o => o.Id == id, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<OrderLine>> BuildLinesAsync(IReadOnlyCollection<OrderItemRequest> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            throw new BusinessRuleException("An order must contain at least one line.");
        }

        if (items.Count > _options.MaxItemsPerOrder)
        {
            throw new BusinessRuleException($"An order cannot contain more than {_options.MaxItemsPerOrder} lines.");
        }

        if (items.Select(i => i.ProductId).Distinct().Count() != items.Count)
        {
            throw new BusinessRuleException("The same product cannot appear on two lines.");
        }

        foreach (var item in items)
        {
            if (item.Quantity < 1 || item.Quantity > _options.MaxQuantityPerLine)
            {
                throw new BusinessRuleException($"Quantity for product {item.ProductId} must be between 1 and {_options.MaxQuantityPerLine}.");
            }
        }

        var productIds = items.Select(i => i.ProductId).ToList();
        var products = await _db.Products
            .AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken)
            .ConfigureAwait(false);

        var lines = new List<OrderLine>(items.Count);
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.ProductId, out var product))
            {
                throw new NotFoundException("Product", item.ProductId);
            }

            if (!product.IsActive)
            {
                throw new BusinessRuleException($"Product {product.Sku} is no longer available.");
            }

            lines.Add(new OrderLine(product.Id, product.Name, product.UnitPrice, item.Quantity));
        }

        return lines;
    }

    private static void EnsureCanView(Order order, CurrentUser user)
    {
        if (!user.CanAccessCustomer(order.CustomerId))
        {
            throw new ForbiddenException("You are not allowed to access this order.");
        }
    }

    private static void EnsureStaff(CurrentUser user)
    {
        if (!user.IsStaff)
        {
            throw new ForbiddenException("This action requires a Manager or Administrator role.");
        }
    }

    private static void EnsureCanAccessRole(CurrentUser user)
    {
        // Defensive check: every role may reach Cancel, ownership and status rules are enforced after loading.
        if (user.Role is not (UserRole.Customer or UserRole.Manager or UserRole.Administrator))
        {
            throw new ForbiddenException("Unknown role.");
        }
    }

    private async Task SaveChangesWithConcurrencyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The order was modified by another request. Reload it and retry.", "concurrency_conflict");
        }
    }

    private async Task InvalidateStatsAsync(CancellationToken cancellationToken)
    {
        await _cache.RemoveAsync(CacheKeys.OrderStats, cancellationToken).ConfigureAwait(false);
    }

    private async Task InvalidateCatalogueAndStatsAsync(Order order, CancellationToken cancellationToken)
    {
        await InvalidateCatalogueAsync(order, cancellationToken).ConfigureAwait(false);
        await InvalidateStatsAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task InvalidateCatalogueAsync(Order order, CancellationToken cancellationToken)
    {
        foreach (var productId in order.Items.Select(i => i.ProductId).Distinct())
        {
            await _catalogCache.InvalidateAsync(productId, cancellationToken).ConfigureAwait(false);
        }
    }

    private static OrderDetailDto MapToDetail(Order order)
        => new(
            order.Id,
            order.OrderNumber,
            order.CustomerId,
            order.Customer?.Name ?? string.Empty,
            order.Status,
            order.ShippingAddress,
            order.Notes,
            order.Subtotal,
            order.TaxAmount,
            order.ShippingAmount,
            order.TotalAmount,
            order.CreatedAtUtc,
            order.UpdatedAtUtc,
            order.SubmittedAtUtc,
            order.ApprovedAtUtc,
            order.ShippedAtUtc,
            order.DeliveredAtUtc,
            order.CancelledAtUtc,
            Convert.ToBase64String(order.RowVersion),
            order.Items
                .OrderBy(i => i.Id)
                .Select(i => new OrderItemDto(i.ProductId, i.ProductNameSnapshot, i.UnitPriceSnapshot, i.Quantity, i.LineTotal))
                .ToList());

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

    private sealed record OrderLine(int ProductId, string ProductName, decimal UnitPrice, int Quantity);
}
