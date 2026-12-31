namespace OrderFlow.Api.Models;

public class Order
{
    public int Id { get; set; }

    /// <summary>Human readable number (for example "ORD-2026-000042"), generated when the order is created.</summary>
    public string OrderNumber { get; set; } = string.Empty;

    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public OrderStatus Status { get; set; } = OrderStatus.Draft;

    public string? ShippingAddress { get; set; }

    public string? Notes { get; set; }

    public decimal Subtotal { get; set; }

    public decimal TaxAmount { get; set; }

    public decimal ShippingAmount { get; set; }

    public decimal TotalAmount { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? SubmittedAtUtc { get; set; }

    public DateTimeOffset? ApprovedAtUtc { get; set; }

    public DateTimeOffset? ShippedAtUtc { get; set; }

    public DateTimeOffset? DeliveredAtUtc { get; set; }

    public DateTimeOffset? CancelledAtUtc { get; set; }

    /// <summary>Optimistic concurrency token: two concurrent status changes cannot both succeed.</summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public List<OrderItem> Items { get; set; } = new();
}
