namespace OrderFlow.Api.Models;

public class Product
{
    public int Id { get; set; }

    /// <summary>Stock keeping unit, unique, upper case (for example "SKU-1042").</summary>
    public string Sku { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public decimal UnitPrice { get; set; }

    public int UnitsInStock { get; set; }

    /// <summary>Stock level at which the nightly low-stock job raises an alert.</summary>
    public int ReorderLevel { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Optimistic concurrency token mapped to SQL Server <c>rowversion</c>.</summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
