using System.Diagnostics.Metrics;

namespace OrderFlow.Api.Telemetry;

/// <summary>
/// Custom application metrics exported through OpenTelemetry / Application Insights.
/// They feed the dashboards and alerts described in docs/monitoring.md.
/// </summary>
public sealed class OrderFlowMetrics
{
    public const string MeterName = "OrderFlow.Api";

    private readonly Counter<long> _orderStatusChanges;
    private readonly Counter<long> _loginFailures;
    private readonly Counter<long> _cacheInvalidations;
    private readonly Histogram<double> _orderValue;
    private int _lowStockCount;

    public OrderFlowMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _orderStatusChanges = meter.CreateCounter<long>("orderflow.orders.status_changes", description: "Order status transitions.");
        _loginFailures = meter.CreateCounter<long>("orderflow.auth.login_failures", description: "Failed login attempts.");
        _cacheInvalidations = meter.CreateCounter<long>("orderflow.catalog.cache_invalidations", description: "Catalogue cache invalidations.");
        _orderValue = meter.CreateHistogram<double>("orderflow.orders.value", unit: "EUR", description: "Total amount of newly created orders.");
        meter.CreateObservableGauge("orderflow.catalog.low_stock_products", () => new Measurement<int>(Volatile.Read(ref _lowStockCount)), description: "Active products at or below their reorder level.");
    }

    public void OrderStatusChanged(string status) => _orderStatusChanges.Add(1, new KeyValuePair<string, object?>("status", status));

    public void OrderCreated(decimal totalAmount) => _orderValue.Record((double)totalAmount);

    public void LoginFailed() => _loginFailures.Add(1);

    public void CatalogCacheInvalidated() => _cacheInvalidations.Add(1);

    public void SetLowStockCount(int count) => Volatile.Write(ref _lowStockCount, count);
}
