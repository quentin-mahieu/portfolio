namespace OrderFlow.Api.Options;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "OrderFlow.Api";

    public string Audience { get; set; } = "OrderFlow.Client";

    /// <summary>Symmetric signing key, supplied through environment variables or Key Vault. Minimum 32 characters.</summary>
    public string Key { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 7;

    public int ClockSkewSeconds { get; set; } = 30;
}

public class OrderOptions
{
    public const string SectionName = "Order";

    public decimal TaxRate { get; set; } = 0.077m;

    public decimal FreeShippingThreshold { get; set; } = 500m;

    public decimal FlatShippingFee { get; set; } = 25m;

    public int MaxItemsPerOrder { get; set; } = 50;

    public int MaxQuantityPerLine { get; set; } = 1000;
}

public class CacheOptions
{
    public const string SectionName = "Cache";

    /// <summary>When true, the API stores cache entries in Redis so every instance sees the same data.</summary>
    public bool RedisEnabled { get; set; }

    public string RedisConnectionString { get; set; } = string.Empty;

    public string InstanceName { get; set; } = "orderflow:";

    public int CatalogPageSeconds { get; set; } = 60;

    public int CatalogItemSeconds { get; set; } = 300;

    public int OrderStatsSeconds { get; set; } = 30;
}

public class SecurityOptions
{
    public const string SectionName = "Security";

    public int MaxFailedLogins { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    public string[] AllowedOrigins { get; set; } = Array.Empty<string>();
}

public class MaintenanceOptions
{
    public const string SectionName = "Maintenance";

    public int RefreshTokenRetentionDays { get; set; } = 30;

    public int AuditLogRetentionDays { get; set; } = 180;
}

public class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>How often the background low-stock scan runs.</summary>
    public int StockCheckIntervalMinutes { get; set; } = 5;
}
