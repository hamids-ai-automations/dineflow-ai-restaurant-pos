using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>
/// A restaurant ticket. Money fields are always recomputed by the pricing engine and stored
/// so that historical receipts never change when the menu is edited later.
/// </summary>
public class Order : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int DailySequence { get; set; }
    public OrderType Type { get; set; } = OrderType.DineIn;
    public OrderStatus Status { get; set; } = OrderStatus.Open;
    public Guid? TableId { get; set; }
    public string? TableName { get; set; }
    public Guid? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public int GuestCount { get; set; } = 1;

    public decimal SubTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal ServiceCharge { get; set; }
    public decimal RoundingAdjustment { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal PaidTotal { get; set; }
    public decimal ChangeGiven { get; set; }

    public string? Notes { get; set; }
    public string? DiscountReason { get; set; }
    public string? DiscountApprovedBy { get; set; }

    public DateTime OpenedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentToKitchenUtc { get; set; }
    public DateTime? ClosedUtc { get; set; }

    public decimal BalanceDue => Money.Round(GrandTotal - PaidTotal);
    public bool IsFullyPaid => PaidTotal >= GrandTotal - 0.01m;

    public List<OrderLine> Lines { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();

    /// <summary>
    /// Keeps the ticket totals consistent after any line/payment change.
    /// Service charge and taxes are supplied by the pricing engine.
    /// </summary>
    public void ApplyTotals(decimal subTotal, decimal discountTotal, decimal taxTotal, decimal serviceCharge, decimal rounding)
    {
        SubTotal = subTotal;
        DiscountTotal = discountTotal;
        TaxTotal = taxTotal;
        ServiceCharge = serviceCharge;
        RoundingAdjustment = rounding;
        GrandTotal = Money.Round(subTotal - discountTotal + taxTotal + serviceCharge + rounding);
        // PaidTotal is maintained by the payment workflow: it must not be recomputed here,
        // otherwise a repricing call on an order whose payments are not loaded would erase it.
    }

    /// <summary>Recomputes <see cref="PaidTotal"/> from completed payments.</summary>
    public void RecalculatePaidTotal()
    {
        PaidTotal = Money.Round(Payments.Where(p => p.Status == PaymentStatus.Completed).Sum(p => p.Amount));
    }
}

public class OrderLine : EntityBase
{
    public Guid OrderId { get; set; }
    public Guid MenuItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string? VariantName { get; set; }
    public string? CategoryName { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Quantity { get; set; } = 1;
    public decimal DiscountAmount { get; set; }
    public decimal TaxRatePercent { get; set; }
    public bool IsTaxInclusive { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public string? Notes { get; set; }
    public string KitchenSection { get; set; } = "Kitchen";
    public KitchenItemStatus KitchenStatus { get; set; } = KitchenItemStatus.NotSent;
    public int PrepMinutes { get; set; } = 10;
    public DateTime? QueuedUtc { get; set; }
    public DateTime? StartedUtc { get; set; }
    public DateTime? ReadyUtc { get; set; }
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }

    public List<OrderLineModifier> Modifiers { get; set; } = new();

    public decimal GrossBeforeDiscount => Money.Round(UnitPrice * Quantity + Modifiers.Sum(m => m.PriceDelta * Quantity));
}

public class OrderLineModifier : EntityBase
{
    public Guid OrderLineId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal PriceDelta { get; set; }
}

public class Payment : EntityBase
{
    public Guid OrderId { get; set; }
    public PaymentMethod Method { get; set; }
    public decimal Amount { get; set; }
    public decimal Tendered { get; set; }
    public decimal Change { get; set; }
    public string? Reference { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Completed;
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public DateTime PaidUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Cash drawer session used for end-of-shift reconciliation.</summary>
public class CashSession : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public DateTime OpenedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedUtc { get; set; }
    public decimal OpeningFloat { get; set; }
    public decimal CashSales { get; set; }
    public decimal CashRefunds { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Variance { get; set; }
    public CashSessionStatus Status { get; set; } = CashSessionStatus.Open;
    public string? Notes { get; set; }
}

/// <summary>Stock levels are decremented through this record when a ticket is completed.</summary>
public class OrderStockDeduction : EntityBase
{
    public Guid OrderId { get; set; }
    public Guid IngredientId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
}
