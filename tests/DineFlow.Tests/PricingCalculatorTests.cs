using DineFlow.Application.Pricing;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using Xunit;

namespace DineFlow.Tests;

/// <summary>
/// Pricing is the money path of the POS, so it is covered before any UI concern: a rounding mistake
/// here shows up on a customer receipt and in the GST return. All expectations below are hand
/// calculated, not copied from the implementation.
/// </summary>
public class PricingCalculatorTests
{
    private static OrderLine Line(decimal unitPrice, decimal quantity, decimal taxRate = 16m, bool inclusive = false) =>
        new()
        {
            ItemName = "Test item",
            UnitPrice = unitPrice,
            Quantity = quantity,
            TaxRatePercent = taxRate,
            IsTaxInclusive = inclusive
        };

    private static Order OrderWith(params OrderLine[] lines)
    {
        var order = new Order { OrderNumber = "TEST-0001", Type = OrderType.DineIn };
        foreach (var line in lines) order.Lines.Add(line);
        return order;
    }

    [Fact]
    public void Recalculate_TaxExclusiveLines_AddsGstOnTopOfNet()
    {
        // 2 x 1000 = 2000 net, 1 x 500 = 500 net. GST 16% => 320 + 80 = 400 tax.
        var order = OrderWith(Line(1000m, 2m), Line(500m, 1m));

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 0m);

        Assert.Equal(2500m, price.SubTotal);
        Assert.Equal(400m, price.TaxTotal);
        Assert.Equal(0m, price.DiscountTotal);
        Assert.Equal(2900m, price.GrandTotal);
        Assert.Equal(2900m, order.GrandTotal);
    }

    [Fact]
    public void Recalculate_TaxInclusiveLine_ExtractsTaxFromGrossPrice()
    {
        // 1160 inclusive at 16% => net 1000, tax 160.
        var order = OrderWith(Line(1160m, 1m, inclusive: true));

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 0m);

        Assert.Equal(160m, price.TaxTotal);
        Assert.Equal(1160m, price.GrandTotal);
    }

    [Fact]
    public void Recalculate_AllocatesOrderDiscountAcrossLinesByGrossValue()
    {
        // Gross 2000 / 500 on a 2500 ticket. A 250 order discount => 200 / 50.
        var order = OrderWith(Line(1000m, 2m), Line(500m, 1m));
        order.DiscountTotal = PricingCalculator.ComputeOrderDiscount(order.Lines, DiscountType.Percentage, 10m);

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 0m);

        Assert.Equal(250m, price.DiscountTotal);
        // The discount shrinks the taxable base, so GST is charged on 2250 net = 360, not 400.
        Assert.Equal(2500m, price.SubTotal);
        Assert.Equal(360m, price.TaxTotal);
        Assert.Equal(2610m, price.GrandTotal);
        Assert.Equal(2088m, order.Lines[0].LineTotal);
        Assert.Equal(522m, order.Lines[1].LineTotal);
    }

    [Fact]
    public void Recalculate_IgnoresVoidedLines()
    {
        var voided = Line(1000m, 1m);
        voided.IsVoided = true;
        var order = OrderWith(Line(500m, 1m), voided);

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 0m);

        Assert.Equal(500m, price.SubTotal);
        Assert.Equal(580m, price.GrandTotal);
    }

    [Fact]
    public void Recalculate_CapsOrderDiscountAtTicketValue()
    {
        var order = OrderWith(Line(100m, 1m));
        order.DiscountTotal = 5000m;

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 0m);

        Assert.Equal(100m, price.DiscountTotal);
        Assert.True(price.GrandTotal >= 0m);
    }

    [Fact]
    public void Recalculate_ServiceChargeIsPercentOfNetAfterDiscount()
    {
        var order = OrderWith(Line(1000m, 1m));

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 10m, roundingStep: 0m);

        Assert.Equal(100m, price.ServiceCharge);
        Assert.Equal(1260m, price.GrandTotal); // 1000 + 160 GST + 100 service
    }

    [Fact]
    public void Recalculate_RoundingStepKeepsCashTotalWhole()
    {
        var order = OrderWith(Line(1003m, 1m, taxRate: 0m));

        var price = PricingCalculator.Recalculate(order, serviceChargePercent: 0m, roundingStep: 5m);

        Assert.Equal(2m, price.Rounding); // 1003 -> 1005
        Assert.Equal(1005m, price.GrandTotal);
    }

    [Fact]
    public void SplitEvenly_AlwaysSumsBackToTheOriginalAmount()
    {
        var shares = PricingCalculator.SplitEvenly(100m, 3);

        Assert.Equal(3, shares.Count);
        Assert.Equal(100m, shares.Sum());
    }

    [Fact]
    public void MarginPercent_UsesSellingPriceAsDenominator()
    {
        Assert.Equal(70m, PricingCalculator.MarginPercent(100m, 30m));
        Assert.Equal(0m, PricingCalculator.MarginPercent(0m, 10m));
    }
}
