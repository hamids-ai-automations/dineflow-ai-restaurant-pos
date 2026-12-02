using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>Top level tenant. All branch data is isolated by this identifier.</summary>
public class Tenant : EntityBase
{
    public string Name { get; set; } = string.Empty;
    public string? ContactEmail { get; set; }
    public string Plan { get; set; } = "Standard";

    public List<Branch> Branches { get; set; } = new();
}

/// <summary>A physical restaurant location.</summary>
public class Branch : EntityBase
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string CurrencyCode { get; set; } = "PKR";
    public string CurrencySymbol { get; set; } = "Rs";
    public string TimeZoneId { get; set; } = "Asia/Karachi";
    public decimal ServiceChargePercent { get; set; }
    public bool IsActive { get; set; } = true;

    public Tenant? Tenant { get; set; }
    public List<Zone> Zones { get; set; } = new();
}

/// <summary>Dining area inside a branch (Hall, Terrace, Rooftop, ...).</summary>
public class Zone : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#2DD4BF";
    public int SortOrder { get; set; }

    public List<RestaurantTable> Tables { get; set; } = new();
}

/// <summary>A seatable table. Position values drive the visual floor plan.</summary>
public class RestaurantTable : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid ZoneId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Seats { get; set; } = 4;
    public TableStatus Status { get; set; } = TableStatus.Available;
    public Guid? CurrentOrderId { get; set; }
    public Guid? AssignedEmployeeId { get; set; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public string Shape { get; set; } = "Square";
}

/// <summary>Table booking linked to a customer.</summary>
public class Reservation : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid? TableId { get; set; }
    public Guid? CustomerId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public int PartySize { get; set; } = 2;
    public DateTime ReservedForUtc { get; set; }
    public ReservationStatus Status { get; set; } = ReservationStatus.Booked;
    public string? Notes { get; set; }
}
