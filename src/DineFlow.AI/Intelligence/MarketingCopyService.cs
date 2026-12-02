using DineFlow.Application.Abstractions;
using DineFlow.Domain.Enums;

namespace DineFlow.AI.Intelligence;

public sealed record MarketingSuggestion(
    string Channel,
    string Headline,
    string Body,
    string Rationale);

/// <summary>
/// Turns analytics into ready-to-post marketing copy. Templates are used by default so the feature
/// works offline; the copilot can rewrite them with a language model when one is configured.
/// </summary>
public sealed class MarketingCopyService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public MarketingCopyService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<List<MarketingSuggestion>> SuggestAsync(Guid branchId, int days = 30, CancellationToken ct = default)
    {
        var to = _clock.UtcNow;
        var from = to.AddDays(-Math.Clamp(days, 7, 120));
        var orders = await _uow.Orders.GetOrdersInRangeAsync(branchId, from, to, ct);
        var completed = orders.Where(o => o.Status == OrderStatus.Completed).ToList();
        if (completed.Count == 0) return new List<MarketingSuggestion>();

        var lines = completed.SelectMany(o => o.Lines.Where(l => !l.IsVoided)).ToList();
        var top = lines
            .GroupBy(l => l.ItemName)
            .Select(g => new { Name = g.Key, Qty = g.Sum(x => x.Quantity), Revenue = g.Sum(x => x.LineTotal) })
            .OrderByDescending(x => x.Revenue)
            .Take(3)
            .ToList();

        var hourly = completed
            .GroupBy(o => o.OpenedUtc.ToLocalTime().Hour)
            .Select(g => new { Hour = g.Key, Revenue = g.Sum(o => o.GrandTotal), Count = g.Count() })
            .OrderBy(h => h.Revenue)
            .ToList();

        var suggestions = new List<MarketingSuggestion>();

        if (top.Count > 0)
        {
            var hero = top[0];
            suggestions.Add(new MarketingSuggestion(
                "Instagram / Facebook",
                $"The {hero.Name} everyone keeps ordering",
                $"Our {hero.Name} is the number one pick this month. Tag someone who needs to try it. Order in store or on delivery today.",
                $"{hero.Name} generated {hero.Revenue:N0} across {hero.Qty:0} units sold in the last {days} days."));
        }

        var quietSlot = hourly.FirstOrDefault();
        if (quietSlot is not null && quietSlot.Revenue >= 0m && hourly.Count >= 4)
        {
            var nextHour = (quietSlot.Hour + 1) % 24;
            suggestions.Add(new MarketingSuggestion(
                "WhatsApp broadcast",
                $"{quietSlot.Hour:00}:00-{nextHour:00}:00 deal",
                $"Early bird: 10% off any main between {quietSlot.Hour:00}:00 and {nextHour:00}:00. Limited tables, mention this message.",
                $"This slot is the quietest of the day at {quietSlot.Revenue:N0} revenue from {quietSlot.Count} bills."));
        }

        var repeatCustomers = await _uow.Repository<Domain.Entities.Customer>()
            .ListAsync(c => c.BranchId == branchId && c.VisitCount >= 3 && !c.IsDeleted, ct);
        if (repeatCustomers.Count > 0)
        {
            suggestions.Add(new MarketingSuggestion(
                "Loyalty email",
                "We saved your usual table",
                "You have visited us three times or more, so here is a complimentary dessert on your next visit. Show this message to your server.",
                $"{repeatCustomers.Count} customers qualify as regulars (3+ visits) and respond best to recognition offers."));
        }

        return suggestions;
    }
}
