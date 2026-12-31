using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Data;
using OrderFlow.Api.Options;
using OrderFlow.Api.Telemetry;

namespace OrderFlow.Api.Services;

/// <summary>
/// Background maintenance job: scans active products at or below their reorder level every
/// Monitoring:StockCheckIntervalMinutes and publishes the count as a metric plus one warning per SKU.
/// </summary>
public sealed class StockAlertService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OrderFlowMetrics _metrics;
    private readonly ILogger<StockAlertService> _logger;
    private readonly TimeSpan _interval;

    public StockAlertService(
        IServiceScopeFactory scopeFactory,
        OrderFlowMetrics metrics,
        IOptions<MonitoringOptions> options,
        ILogger<StockAlertService> logger)
    {
        _scopeFactory = scopeFactory;
        _metrics = metrics;
        _logger = logger;
        _interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.StockCheckIntervalMinutes));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let migrations and seeding finish before the first scan.
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failed scan must never stop the worker; the next tick retries.
                _logger.LogError(ex, "Low-stock scan failed; it will run again in {Interval}", _interval);
            }

            try
            {
                await Task.Delay(_interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var lowStock = await db.Products
            .AsNoTracking()
            .Where(p => p.IsActive && p.UnitsInStock <= p.ReorderLevel)
            .Select(p => new { p.Sku, p.Name, p.UnitsInStock, p.ReorderLevel })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        _metrics.SetLowStockCount(lowStock.Count);
        foreach (var product in lowStock)
        {
            _logger.LogWarning("Low stock: {Sku} {ProductName} has {UnitsInStock} unit(s), reorder level {ReorderLevel}", product.Sku, product.Name, product.UnitsInStock, product.ReorderLevel);
        }
    }
}

public sealed class CacheHealthCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    private readonly ICaching.ICacheService _cache;

    public CacheHealthCheck(ICaching.ICacheService cache)
    {
        _cache = cache;
    }

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var probe = new CacheProbe(Guid.NewGuid().ToString("N"));
            var key = "health:probe:" + probe.Value;
            await _cache.SetAsync(key, probe, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            var roundTrip = await _cache.GetAsync<CacheProbe>(key, cancellationToken).ConfigureAwait(false);
            await _cache.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
            return roundTrip?.Value == probe.Value
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Cache round-trip succeeded.")
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Degraded("Cache round-trip returned an unexpected value.");
        }
        catch (Exception ex)
        {
            return new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult(context.Registration.FailureStatus, "Cache is unreachable.", exception: ex);
        }
    }

    private sealed record CacheProbe(string Value);
}
