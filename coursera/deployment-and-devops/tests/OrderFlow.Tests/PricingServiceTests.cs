using Microsoft.Extensions.Options;
using OrderFlow.Api.Options;
using OrderFlow.Api.Services;
using Xunit;

namespace OrderFlow.Tests;

public class PricingServiceTests
{
    private readonly PricingService _pricing = new(Options.Create(new OrderOptions
    {
        TaxRate = 0.077m,
        FreeShippingThreshold = 500m,
        FlatShippingFee = 25m
    }));

    [Fact]
    public void CalculateTotals_BelowFreeShippingThreshold_AddsFlatShippingFee()
    {
        var totals = _pricing.CalculateTotals(new[] { (249.00m, 1) });

        Assert.Equal(249.00m, totals.Subtotal);
        Assert.Equal(19.17m, totals.TaxAmount);
        Assert.Equal(25.00m, totals.ShippingAmount);
        Assert.Equal(293.17m, totals.TotalAmount);
    }

    [Fact]
    public void CalculateTotals_AtFreeShippingThreshold_ShipsFree()
    {
        var totals = _pricing.CalculateTotals(new[] { (250.00m, 2) });

        Assert.Equal(500.00m, totals.Subtotal);
        Assert.Equal(38.50m, totals.TaxAmount);
        Assert.Equal(0.00m, totals.ShippingAmount);
        Assert.Equal(538.50m, totals.TotalAmount);
    }

    [Fact]
    public void CalculateTotals_EmptyOrder_IsZeroWithoutShipping()
    {
        var totals = _pricing.CalculateTotals(Array.Empty<(decimal, int)>());

        Assert.Equal(0m, totals.Subtotal);
        Assert.Equal(0m, totals.TaxAmount);
        Assert.Equal(0m, totals.ShippingAmount);
        Assert.Equal(0m, totals.TotalAmount);
    }

    [Fact]
    public void CalculateLineTotal_RoundsHalfAwayFromZeroToTheCent()
    {
        Assert.Equal(4.95m, _pricing.CalculateLineTotal(4.945m, 1));
        Assert.Equal(4.94m, _pricing.CalculateLineTotal(4.944m, 1));
        Assert.Equal(0.03m, _pricing.CalculateLineTotal(0.015m, 2));
    }

    [Fact]
    public void CalculateTotals_MultipleLines_SumsRoundedLineTotals()
    {
        // 3 x 39.50 = 118.50 and 1 x 419.00 = 419.00 -> 537.50, above the free-shipping threshold.
        var totals = _pricing.CalculateTotals(new[] { (39.50m, 3), (419.00m, 1) });

        Assert.Equal(537.50m, totals.Subtotal);
        Assert.Equal(41.39m, totals.TaxAmount); // 537.50 * 0.077 = 41.3875 -> 41.39
        Assert.Equal(0m, totals.ShippingAmount);
        Assert.Equal(578.89m, totals.TotalAmount);
    }
}
