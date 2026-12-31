using Microsoft.Extensions.Options;
using OrderFlow.Api.Options;

namespace OrderFlow.Api.Services;

public sealed record OrderTotals(decimal Subtotal, decimal TaxAmount, decimal ShippingAmount, decimal TotalAmount);

public interface IPricingService
{
    decimal CalculateLineTotal(decimal unitPrice, int quantity);

    OrderTotals CalculateTotals(IEnumerable<(decimal UnitPrice, int Quantity)> lines);
}

/// <summary>
/// Single place where money is computed: line totals, tax and the flat shipping fee with its
/// free-shipping threshold. Values come from configuration (Order section) so finance can change
/// them without a deployment.
/// </summary>
public sealed class PricingService : IPricingService
{
    private readonly OrderOptions _options;

    public PricingService(IOptions<OrderOptions> options)
    {
        _options = options.Value;
    }

    public decimal CalculateLineTotal(decimal unitPrice, int quantity)
        => Math.Round(unitPrice * quantity, 2, MidpointRounding.AwayFromZero);

    public OrderTotals CalculateTotals(IEnumerable<(decimal UnitPrice, int Quantity)> lines)
    {
        var subtotal = 0m;
        foreach (var (unitPrice, quantity) in lines)
        {
            subtotal += CalculateLineTotal(unitPrice, quantity);
        }

        var tax = Math.Round(subtotal * _options.TaxRate, 2, MidpointRounding.AwayFromZero);
        var shipping = subtotal == 0m || subtotal >= _options.FreeShippingThreshold ? 0m : _options.FlatShippingFee;
        return new OrderTotals(subtotal, tax, shipping, subtotal + tax + shipping);
    }
}
