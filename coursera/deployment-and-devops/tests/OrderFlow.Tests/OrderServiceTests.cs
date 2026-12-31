using System.Diagnostics.Metrics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Caching;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Options;
using OrderFlow.Api.Security;
using OrderFlow.Api.Services;
using OrderFlow.Api.Telemetry;
using Xunit;

namespace OrderFlow.Tests;

public sealed class OrderServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly TestAppDbContext _db;
    private readonly OrderService _orders;
    private readonly Customer _customer;
    private readonly Customer _otherCustomer;
    private readonly Product _chair;
    private readonly Product _desk;
    private readonly CurrentUser _customerUser;
    private readonly CurrentUser _otherCustomerUser;
    private readonly CurrentUser _managerUser;

    public OrderServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        _db = new TestAppDbContext(dbOptions);
        _db.Database.EnsureCreated();

        _customer = new Customer { Name = "Alder & Finch Retail", ContactName = "Purchasing desk", IsActive = true };
        _otherCustomer = new Customer { Name = "Bluebird Office Supplies", ContactName = "Procurement team", IsActive = true };
        _chair = new Product { Sku = "SKU-1001", Name = "Ergonomic office chair", Category = "Furniture", UnitPrice = 100.00m, UnitsInStock = 50, ReorderLevel = 10, IsActive = true };
        _desk = new Product { Sku = "SKU-1002", Name = "Standing desk, electric", Category = "Furniture", UnitPrice = 450.00m, UnitsInStock = 10, ReorderLevel = 5, IsActive = true };
        _db.Customers.AddRange(_customer, _otherCustomer);
        _db.Products.AddRange(_chair, _desk);
        _db.SaveChanges();

        _customerUser = new CurrentUser(11, "customer1", UserRole.Customer, _customer.Id);
        _otherCustomerUser = new CurrentUser(12, "customer2", UserRole.Customer, _otherCustomer.Id);
        _managerUser = new CurrentUser(2, "manager", UserRole.Manager, null);

        var orderOptions = new OrderOptions { TaxRate = 0.077m, FreeShippingThreshold = 500m, FlatShippingFee = 25m, MaxItemsPerOrder = 50, MaxQuantityPerLine = 1000 };
        var cacheOptions = new CacheOptions();
        var cache = new MemoryCacheService(new MemoryCache(new MemoryCacheOptions()));
        var catalogCache = new CatalogCache(cache, Options.Create(cacheOptions));
        var metrics = new OrderFlowMetrics(new TestMeterFactory());

        _orders = new OrderService(
            _db,
            new PricingService(Options.Create(orderOptions)),
            catalogCache,
            cache,
            Options.Create(orderOptions),
            Options.Create(cacheOptions),
            metrics,
            TimeProvider.System,
            NullLogger<OrderService>.Instance);
    }

    [Fact]
    public async Task CreateDraft_ComputesTotalsAndAssignsReadableOrderNumber()
    {
        var order = await CreateDraftAsync(_chair.Id, 2);

        Assert.Equal(OrderStatus.Draft, order.Status);
        Assert.Equal(200.00m, order.Subtotal);
        Assert.Equal(15.40m, order.TaxAmount);
        Assert.Equal(25.00m, order.ShippingAmount);
        Assert.Equal(240.40m, order.TotalAmount);
        Assert.Matches(@"^ORD-\d{4}-\d{6}$", order.OrderNumber);
        Assert.Single(order.Items);
        Assert.Equal(240.40m, order.Items[0].LineTotal);

        var audit = await _db.AuditLogs.AsNoTracking().SingleAsync(a => a.EntityType == "Order" && a.Action == "Created");
        Assert.Equal(order.OrderNumber, audit.EntityId);
        Assert.Equal("customer1", audit.PerformedBy);
    }

    [Fact]
    public async Task CreateDraft_AboveFreeShippingThreshold_ChargesNoShipping()
    {
        var order = await CreateDraftAsync(_desk.Id, 2);

        Assert.Equal(900.00m, order.Subtotal);
        Assert.Equal(69.30m, order.TaxAmount);
        Assert.Equal(0.00m, order.ShippingAmount);
        Assert.Equal(969.30m, order.TotalAmount);
    }

    [Fact]
    public async Task Create_StaffWithoutCustomerId_IsRejected()
    {
        var request = new OrderCreateRequest
        {
            Items = { new OrderItemRequest { ProductId = _chair.Id, Quantity = 1 } }
        };

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => _orders.CreateAsync(request, _managerUser));
        Assert.Contains("CustomerId", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FullLifecycle_ReservesStockOnApprovalAndCompletes()
    {
        var order = await CreateDraftAsync(_chair.Id, 3);

        var submitted = await _orders.SubmitAsync(order.Id, _customerUser);
        Assert.Equal(OrderStatus.Submitted, submitted.Status);
        Assert.NotNull(submitted.SubmittedAtUtc);

        var approved = await _orders.ApproveAsync(order.Id, _managerUser);
        Assert.Equal(OrderStatus.Approved, approved.Status);
        Assert.Equal(47, await StockOfAsync(_chair.Id));

        var shipped = await _orders.ShipAsync(order.Id, _managerUser);
        Assert.Equal(OrderStatus.Shipped, shipped.Status);

        var delivered = await _orders.DeliverAsync(order.Id, _managerUser);
        Assert.Equal(OrderStatus.Delivered, delivered.Status);
        Assert.NotNull(delivered.DeliveredAtUtc);
        Assert.Equal(47, await StockOfAsync(_chair.Id));

        var actions = await _db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "Order" && a.EntityId == order.OrderNumber)
            .Select(a => a.Action)
            .ToListAsync();
        Assert.Contains("Submitted", actions);
        Assert.Contains("Approved", actions);
        Assert.Contains("Shipped", actions);
        Assert.Contains("Delivered", actions);
    }

    [Fact]
    public async Task Approve_WhenStockRanOutAfterSubmission_ThrowsConflictAndKeepsOrderSubmitted()
    {
        var order = await CreateDraftAsync(_chair.Id, 10);
        await _orders.SubmitAsync(order.Id, _customerUser);

        // Another order consumed the stock between submission and approval.
        await _db.Products.Where(p => p.Id == _chair.Id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UnitsInStock, 4));
        _db.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<ConflictException>(() => _orders.ApproveAsync(order.Id, _managerUser));

        Assert.Equal("insufficient_stock", exception.Code);
        Assert.Equal(4, await StockOfAsync(_chair.Id));
        var reloaded = await _orders.GetOrderAsync(order.Id, _managerUser);
        Assert.Equal(OrderStatus.Submitted, reloaded.Status);
    }

    [Fact]
    public async Task Cancel_ApprovedOrder_ReleasesReservedStock()
    {
        var order = await CreateDraftAsync(_chair.Id, 4);
        await _orders.SubmitAsync(order.Id, _customerUser);
        await _orders.ApproveAsync(order.Id, _managerUser);
        Assert.Equal(46, await StockOfAsync(_chair.Id));

        var cancelled = await _orders.CancelAsync(order.Id, _managerUser);

        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.NotNull(cancelled.CancelledAtUtc);
        Assert.Equal(50, await StockOfAsync(_chair.Id));
    }

    [Fact]
    public async Task Cancel_CustomerCanOnlyCancelOwnDraftOrSubmittedOrders()
    {
        var order = await CreateDraftAsync(_chair.Id, 1);

        await Assert.ThrowsAsync<ForbiddenException>(() => _orders.CancelAsync(order.Id, _otherCustomerUser));

        var cancelled = await _orders.CancelAsync(order.Id, _customerUser);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal(50, await StockOfAsync(_chair.Id)); // draft never reserved stock, so nothing is added back
    }

    [Fact]
    public async Task Cancel_CustomerCannotCancelApprovedOrder()
    {
        var order = await CreateDraftAsync(_chair.Id, 2);
        await _orders.SubmitAsync(order.Id, _customerUser);
        await _orders.ApproveAsync(order.Id, _managerUser);

        await Assert.ThrowsAsync<ForbiddenException>(() => _orders.CancelAsync(order.Id, _customerUser));
        Assert.Equal(48, await StockOfAsync(_chair.Id));
    }

    [Fact]
    public async Task GetOrder_ForAnotherCustomer_IsForbidden()
    {
        var order = await CreateDraftAsync(_chair.Id, 1);

        await Assert.ThrowsAsync<ForbiddenException>(() => _orders.GetOrderAsync(order.Id, _otherCustomerUser));
    }

    [Fact]
    public async Task GetOrders_CustomerOnlySeesOwnOrders_StaffSeesAll()
    {
        var own = await CreateDraftAsync(_chair.Id, 1);
        var staffOrder = await _orders.CreateAsync(new OrderCreateRequest
        {
            CustomerId = _otherCustomer.Id,
            Items = { new OrderItemRequest { ProductId = _chair.Id, Quantity = 1 } }
        }, _managerUser);

        var customerPage = await _orders.GetOrdersAsync(new OrderQuery(1, 20, null, null, null), _customerUser);
        Assert.Equal(1, customerPage.TotalCount);
        Assert.Equal(own.Id, customerPage.Items[0].Id);

        var staffPage = await _orders.GetOrdersAsync(new OrderQuery(1, 20, null, null, null), _managerUser);
        Assert.Equal(2, staffPage.TotalCount);
        Assert.Contains(staffPage.Items, o => o.Id == staffOrder.Id);
    }

    [Fact]
    public async Task UpdateDraft_ReplacesLinesAndRecomputesTotals()
    {
        var order = await CreateDraftAsync(_chair.Id, 1);

        var updated = await _orders.UpdateDraftAsync(order.Id, new OrderUpdateRequest
        {
            Items =
            {
                new OrderItemRequest { ProductId = _chair.Id, Quantity = 1 },
                new OrderItemRequest { ProductId = _desk.Id, Quantity = 2 }
            }
        }, _customerUser);

        Assert.Equal(2, updated.Items.Count);
        Assert.Equal(1000.00m, updated.Subtotal);
        Assert.Equal(77.00m, updated.TaxAmount);
        Assert.Equal(0.00m, updated.ShippingAmount);
        Assert.Equal(1077.00m, updated.TotalAmount);
    }

    [Fact]
    public async Task UpdateDraft_AfterSubmission_IsRejected()
    {
        var order = await CreateDraftAsync(_chair.Id, 1);
        await _orders.SubmitAsync(order.Id, _customerUser);

        var request = new OrderUpdateRequest
        {
            Items = { new OrderItemRequest { ProductId = _chair.Id, Quantity = 2 } }
        };

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => _orders.UpdateDraftAsync(order.Id, request, _customerUser));
        Assert.Contains("draft", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Submit_WhenStockIsInsufficient_IsRejected()
    {
        var order = await CreateDraftAsync(_chair.Id, 5);
        await _db.Products.Where(p => p.Id == _chair.Id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UnitsInStock, 2));
        _db.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => _orders.SubmitAsync(order.Id, _customerUser));

        Assert.Contains("Insufficient stock", exception.Message, StringComparison.OrdinalIgnoreCase);
        var reloaded = await _orders.GetOrderAsync(order.Id, _customerUser);
        Assert.Equal(OrderStatus.Draft, reloaded.Status);
    }

    [Fact]
    public async Task Approve_ByCustomer_IsForbidden()
    {
        var order = await CreateDraftAsync(_chair.Id, 1);
        await _orders.SubmitAsync(order.Id, _customerUser);

        await Assert.ThrowsAsync<ForbiddenException>(() => _orders.ApproveAsync(order.Id, _customerUser));
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private Task<OrderDetailDto> CreateDraftAsync(int productId, int quantity, CurrentUser? user = null)
        => _orders.CreateAsync(new OrderCreateRequest
        {
            Items = { new OrderItemRequest { ProductId = productId, Quantity = quantity } }
        }, user ?? _customerUser);

    private async Task<int> StockOfAsync(int productId)
    {
        _db.ChangeTracker.Clear();
        return await _db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.UnitsInStock).SingleAsync();
    }

    /// <summary>
    /// SQLite has no server-generated rowversion column. The concurrency tokens keep their meaning
    /// (a random 8-byte value per row is generated on insert), which is enough for the lifecycle tests.
    /// </summary>
    private sealed class TestAppDbContext : AppDbContext
    {
        public TestAppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Product>().Property(p => p.RowVersion).IsConcurrencyToken().ValueGeneratedOnAdd().HasDefaultValueSql("randomblob(8)");
            modelBuilder.Entity<Order>().Property(o => o.RowVersion).IsConcurrencyToken().ValueGeneratedOnAdd().HasDefaultValueSql("randomblob(8)");
        }
    }

    private sealed class TestMeterFactory : IMeterFactory
    {
        public Meter Create(MeterOptions options) => new(options);

        public void Dispose()
        {
        }
    }
}
