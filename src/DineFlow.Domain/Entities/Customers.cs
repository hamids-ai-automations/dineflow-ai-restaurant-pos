using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>Loyalty-aware customer profile. Contact data is kept minimal (data minimisation).</summary>
public class Customer : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public DateTime? BirthDateUtc { get; set; }
    public int LoyaltyPoints { get; set; }
    public LoyaltyTier Tier { get; set; } = LoyaltyTier.Bronze;
    public decimal LifetimeSpend { get; set; }
    public int VisitCount { get; set; }
    public DateTime? LastVisitUtc { get; set; }
    public bool MarketingConsent { get; set; }
    public string? Preferences { get; set; }

    public DateTime? LastOrderUtc { get; set; }
    public int DaysSinceLastVisit =>
        LastVisitUtc is null ? 999 : (int)(DateTime.UtcNow - LastVisitUtc.Value).TotalDays;
}

public class LoyaltyTransaction : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public int Points { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? OrderId { get; set; }
    public DateTime OccurredUtc { get; set; } = DateTime.UtcNow;
}

public class CustomerFeedback : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid? CustomerId { get; set; }
    public Guid? OrderId { get; set; }
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime SubmittedUtc { get; set; } = DateTime.UtcNow;
}
