using DineFlow.Domain.Common;

namespace DineFlow.Domain.Entities;

/// <summary>Configurable tax used on menu items (GST, VAT, sales tax, ...).</summary>
public class TaxRate : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal RatePercent { get; set; }
    /// <summary>When true the menu price already contains the tax amount.</summary>
    public bool IsInclusive { get; set; }
    public bool IsDefault { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public class Category : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#38BDF8";
    public string? IconGlyph { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public List<MenuItem> Items { get; set; } = new();
}

/// <summary>A sellable product. Cost price is stored so margin analysis works offline.</summary>
public class MenuItem : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Sku { get; set; }
    public string? ImagePath { get; set; }
    public decimal Price { get; set; }
    public decimal CostPrice { get; set; }
    public Guid? TaxRateId { get; set; }
    public decimal TaxRatePercent { get; set; }
    public bool IsTaxInclusive { get; set; }
    public int PrepMinutes { get; set; } = 10;
    public bool IsActive { get; set; } = true;
    public bool IsAvailable { get; set; } = true;
    public bool IsSeasonal { get; set; }
    public bool TrackStock { get; set; }
    public string KitchenSection { get; set; } = "Kitchen";
    public int SortOrder { get; set; }

    public Category? Category { get; set; }
    public List<MenuItemVariant> Variants { get; set; } = new();
    public List<RecipeLine> Recipe { get; set; } = new();
}

/// <summary>Size or portion option (Small / Medium / Large).</summary>
public class MenuItemVariant : EntityBase
{
    public Guid MenuItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal PriceDelta { get; set; }
    public bool IsDefault { get; set; }
}

/// <summary>Group of add-ons, e.g. "Sauces" or "Extras".</summary>
public class ModifierGroup : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MinSelection { get; set; }
    public int MaxSelection { get; set; } = 3;
    public bool IsRequired { get; set; }

    public List<ModifierOption> Options { get; set; } = new();
}

public class ModifierOption : EntityBase
{
    public Guid ModifierGroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal PriceDelta { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Many-to-many link: which modifier groups a menu item offers.</summary>
public class MenuItemModifierGroup : EntityBase
{
    public Guid MenuItemId { get; set; }
    public Guid ModifierGroupId { get; set; }
}
