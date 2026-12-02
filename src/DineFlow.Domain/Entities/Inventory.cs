using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>Raw material or purchased good tracked in stock (beef, flour, milk...).</summary>
public class Ingredient : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string Unit { get; set; } = "kg";
    /// <summary>Weighted average cost per base unit.</summary>
    public decimal CostPerUnit { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal MinimumStock { get; set; }
    public decimal ReorderQuantity { get; set; }
    public bool TracksExpiry { get; set; }
    public DateTime? NearestExpiryUtc { get; set; }
    public bool IsActive { get; set; } = true;

    public decimal StockValue => Money.Round(CurrentStock * CostPerUnit);
    public bool IsLowStock => CurrentStock <= MinimumStock;
}

public class Supplier : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? TaxNumber { get; set; }
    public int PaymentTermsDays { get; set; } = 15;
    public bool IsActive { get; set; } = true;
}

public class PurchaseOrder : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public DateTime OrderedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReceivedUtc { get; set; }
    public string? Notes { get; set; }
    public string? InvoiceNumber { get; set; }
    public Guid? CreatedByEmployeeId { get; set; }

    public Supplier? Supplier { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = new();

    public decimal Total => Money.Round(Lines.Sum(l => l.Quantity * l.UnitCost));
}

public class PurchaseOrderLine : EntityBase
{
    public Guid PurchaseOrderId { get; set; }
    public Guid IngredientId { get; set; }
    public string IngredientName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal ReceivedQuantity { get; set; }

    public decimal LineTotal => Money.Round(Quantity * UnitCost);
}

/// <summary>Recipe / bill of materials: how much of an ingredient one menu item consumes.</summary>
public class RecipeLine : EntityBase
{
    public Guid MenuItemId { get; set; }
    public Guid IngredientId { get; set; }
    public string IngredientName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "kg";
    /// <summary>Waste allowance percentage applied on top of the recipe quantity.</summary>
    public decimal WastagePercent { get; set; }
}

/// <summary>Immutable audit trail of every stock change (append only).</summary>
public class StockMovement : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid IngredientId { get; set; }
    public string IngredientName { get; set; } = string.Empty;
    public StockMovementType Type { get; set; }
    /// <summary>Signed quantity: negative for consumption, positive for receipts.</summary>
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal BalanceAfter { get; set; }
    public string? Reference { get; set; }
    public Guid? ReferenceId { get; set; }
    public Guid? EmployeeId { get; set; }
    public string? Reason { get; set; }
    public DateTime OccurredUtc { get; set; } = DateTime.UtcNow;
}
