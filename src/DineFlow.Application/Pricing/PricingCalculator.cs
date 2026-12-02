using DineFlow.Domain.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Pricing;

/// <summary>Result of pricing a single ticket line.</summary>
public sealed record LinePrice(decimal Gross, decimal Discount, decimal TaxableNet, decimal Tax, decimal Total);

/// <summary>Result of pricing a whole ticket.</summary>
public sealed record OrderPrice(
    decimal SubTotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal ServiceCharge,
    decimal Rounding,
    decimal GrandTotal);

/// <summary>
/// Deterministic, side-effect free pricing engine.
/// Rules implemented here are documented in docs/architecture.md (section "Pricing rules").
///
///  * Line gross  = (unit price + modifier deltas) * quantity
///  * Line net    = gross - line discount - allocated order discount
///  * Tax exclusive: tax = net * rate,            taxable net = net
///  * Tax inclusive: tax = net - net / (1+rate),  taxable net = net - tax
///  * SubTotal    = sum(taxable net) + sum(discounts)   (pre-tax, pre-discount revenue)
///  * GrandTotal  = SubTotal - DiscountTotal + TaxTotal + ServiceCharge + Rounding
/// </summary>
public static class PricingCalculator
{
    public const decimal DefaultServiceChargePercent = 0m;
    public const decimal DefaultRoundingStep = 0m;

    /// <summary>Prices one line with an optional proportional share of an order-level discount.</summary>
    public static LinePrice PriceLine(OrderLine line, decimal allocatedOrderDiscount = 0m)
    {
        var gross = line.GrossBeforeDiscount;
        var discount = Money.Round(line.DiscountAmount) + Money.Round(allocatedOrderDiscount);
        discount = Money.Clamp(discount, 0m, gross);

        var net = gross - discount;
        var rate = line.TaxRatePercent / 100m;

        decimal tax;
        decimal taxableNet;
        if (line.IsTaxInclusive)
        {
            taxableNet = rate <= 0m ? net : Money.Round(net / (1m + rate));
            tax = Money.Round(net - taxableNet);
        }
        else
        {
            taxableNet = Money.Round(net);
            tax = Money.Round(net * rate);
        }

        var total = line.IsTaxInclusive ? Money.Round(net) : Money.Round(net + tax);
        return new LinePrice(Money.Round(gross), discount, taxableNet, tax, total);
    }

    /// <summary>
    /// Recomputes every line, distributes the order level discount proportionally to line value,
    /// adds the service charge and applies cash rounding. Mutates the supplied order.
    /// </summary>
    public static OrderPrice Recalculate(
        Order order,
        decimal serviceChargePercent = DefaultServiceChargePercent,
        decimal roundingStep = DefaultRoundingStep)
    {
        ArgumentNullException.ThrowIfNull(order);

        var activeLines = order.Lines.Where(l => !l.IsVoided).ToList();
        var grossTotal = activeLines.Sum(l => l.GrossBeforeDiscount);
        var lineDiscounts = activeLines.Sum(l => l.DiscountAmount);
        var orderDiscount = Math.Max(0m, order.DiscountTotal - lineDiscounts);

        // Guard: an order discount can never exceed the value of the ticket.
        var maxOrderDiscount = Math.Max(0m, grossTotal - lineDiscounts);
        if (orderDiscount > maxOrderDiscount)
        {
            orderDiscount = maxOrderDiscount;
            order.DiscountTotal = Money.Round(lineDiscounts + orderDiscount);
        }

        decimal subTotal = 0m, taxTotal = 0m, discountTotal = 0m, lineTotalSum = 0m;

        foreach (var line in activeLines)
        {
            var share = grossTotal <= 0m ? 0m : Money.Round(orderDiscount * (line.GrossBeforeDiscount / grossTotal));
            var price = PriceLine(line, share);

            line.TaxAmount = price.Tax;
            line.LineTotal = price.Total;

            subTotal += price.TaxableNet + price.Discount;
            taxTotal += price.Tax;
            discountTotal += price.Discount;
            lineTotalSum += price.Total;
        }

        var serviceCharge = Money.Round((subTotal - discountTotal) * (serviceChargePercent / 100m));
        var rawTotal = lineTotalSum + serviceCharge;

        var rounding = roundingStep > 0m
            ? Money.Round(Math.Round(rawTotal / roundingStep, MidpointRounding.AwayFromZero) * roundingStep - rawTotal)
            : 0m;

        var grandTotal = Money.Round(rawTotal + rounding);

        order.ApplyTotals(Money.Round(subTotal), Money.Round(discountTotal), Money.Round(taxTotal), serviceCharge, rounding);

        return new OrderPrice(
            Money.Round(subTotal),
            Money.Round(discountTotal),
            Money.Round(taxTotal),
            serviceCharge,
            rounding,
            grandTotal);
    }

    /// <summary>Estimated food cost of a ticket line based on the item's stored cost price.</summary>
    public static decimal EstimateLineCost(OrderLine line, decimal unitCost) =>
        Money.Round(unitCost * line.Quantity);

    /// <summary>Gross margin percentage for a selling price and a cost price.</summary>
    public static decimal MarginPercent(decimal price, decimal cost) =>
        price <= 0m ? 0m : Money.Round((price - cost) / price * 100m);

    /// <summary>
    /// Applies a percentage or fixed discount at order level. The amount is stored on the order
    /// and then distributed proportionally by <see cref="Recalculate"/>.
    /// </summary>
    public static decimal ComputeOrderDiscount(IEnumerable<OrderLine> lines, DiscountType type, decimal value)
    {
        var gross = lines.Where(l => !l.IsVoided).Sum(l => l.GrossBeforeDiscount - l.DiscountAmount);
        if (gross <= 0m || value <= 0m) return 0m;

        var amount = type == DiscountType.Percentage
            ? gross * (Math.Min(value, 100m) / 100m)
            : Math.Min(value, gross);

        return Money.Round(amount);
    }

    /// <summary>
    /// Splits a ticket total into <paramref name="ways"/> equal parts, assigning the rounding
    /// remainder to the first share so the parts always sum back to the total.
    /// </summary>
    public static IReadOnlyList<decimal> SplitEvenly(decimal total, int ways)
    {
        if (ways <= 0) throw new ArgumentOutOfRangeException(nameof(ways));
        var per = Money.Round(total / ways);
        var parts = new List<decimal>(ways);
        for (var i = 0; i < ways; i++) parts.Add(per);

        var diff = Money.Round(total - per * ways);
        if (diff != 0m) parts[0] = Money.Round(parts[0] + diff);
        return parts;
    }
}
