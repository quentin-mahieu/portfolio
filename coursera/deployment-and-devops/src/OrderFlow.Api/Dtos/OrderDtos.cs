using System.ComponentModel.DataAnnotations;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Dtos;

public class OrderItemRequest
{
    [Range(1, int.MaxValue)]
    public int ProductId { get; set; }

    [Range(1, 1000)]
    public int Quantity { get; set; }
}

public class OrderCreateRequest
{
    /// <summary>Required for staff accounts; Customer accounts always order for their own linked customer.</summary>
    public int? CustomerId { get; set; }

    [StringLength(300)]
    public string? ShippingAddress { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    [Required]
    [MinLength(1)]
    [MaxLength(50)]
    public List<OrderItemRequest> Items { get; set; } = new();
}

public class OrderUpdateRequest
{
    [StringLength(300)]
    public string? ShippingAddress { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    [Required]
    [MinLength(1)]
    [MaxLength(50)]
    public List<OrderItemRequest> Items { get; set; } = new();
}

public record OrderItemDto(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public record OrderSummaryDto(
    int Id,
    string OrderNumber,
    int CustomerId,
    string CustomerName,
    OrderStatus Status,
    decimal TotalAmount,
    int ItemCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public record OrderDetailDto(
    int Id,
    string OrderNumber,
    int CustomerId,
    string CustomerName,
    OrderStatus Status,
    string? ShippingAddress,
    string? Notes,
    decimal Subtotal,
    decimal TaxAmount,
    decimal ShippingAmount,
    decimal TotalAmount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? SubmittedAtUtc,
    DateTimeOffset? ApprovedAtUtc,
    DateTimeOffset? ShippedAtUtc,
    DateTimeOffset? DeliveredAtUtc,
    DateTimeOffset? CancelledAtUtc,
    string RowVersion,
    IReadOnlyList<OrderItemDto> Items);

public record OrderStatsDto(int TotalOrders, int OpenOrders, int ShippedThisMonth, decimal RevenueThisMonth);

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}
