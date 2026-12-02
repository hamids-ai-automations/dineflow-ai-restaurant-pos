using DineFlow.Application.Abstractions;
using DineFlow.Application.Pricing;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Services;

public sealed record TopItem(string Name, decimal Quantity, decimal Revenue);
public sealed record HourlyPoint(int Hour, decimal Revenue, int Orders);
public sealed record DailyPoint(DateOnly Day, decimal Revenue, int Orders);
public sealed record PaymentMixPoint(string Method, decimal Amount, int Count);

public sealed record DashboardSnapshot(
    DateOnly Day,
    decimal Revenue,
    decimal RevenueYesterday,
    int OrderCount,
    int OrderCountYesterday,
    decimal AverageTicket,
    decimal GrossSubTotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal FoodCost,
    decimal MarginPercent,
    decimal PaymentMixTotal,
    IReadOnlyList<TopItem> TopItems,
    IReadOnlyList<HourlyPoint> HourlySales,
    IReadOnlyList<PaymentMixPoint> PaymentMix,
    IReadOnlyList<DailyPoint> Trend,
    int OpenOrders,
    int OpenTableCount,
    int KitchenQueue,
    int LowStockCount);

/// <summary>
/// Read-model service for reporting. All figures are derived from completed tickets, so an open
/// table never inflates revenue.
/// </summary>
public sealed class AnalyticsService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public AnalyticsService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<DashboardSnapshot> GetDashboardAsync(Guid branchId, CancellationToken ct = default)
    {
        var today = _clock.Today;
        var yesterday = today.AddDays(-1);

        var todayOrders = await _uow.Orders.GetOrdersForDayAsync(branchId, today, ct);
        var yesterdayOrders = await _uow.Orders.GetOrdersForDayAsync(branchId, yesterday, ct);
        var weekOrders = await _uow.Orders.GetOrdersInRangeAsync(
            branchId,
            DateTime.UtcNow.Date.AddDays(-6),
            DateTime.UtcNow.Date.AddDays(1),
            ct);

        var menu = await _uow.Menu.GetFullMenuAsync(branchId, ct);
        var costByItem = menu.ToDictionary(m => m.Id, m => m.CostPrice);

        var completed = todayOrders.Where(o => o.Status == OrderStatus.Completed).ToList();
        var completedYesterday = yesterdayOrders.Where(o => o.Status == OrderStatus.Completed).ToList();

        var revenue = completed.Sum(o => o.GrandTotal);
        var revenueYesterday = completedYesterday.Sum(o => o.GrandTotal);

        var lines = completed.SelectMany(o => o.Lines.Where(l => !l.IsVoided)).ToList();
        var foodCost = lines.Sum(l => costByItem.TryGetValue(l.MenuItemId, out var cost) ? cost * l.Quantity : 0m);
        var grossSubTotal = completed.Sum(o => o.SubTotal);

        var topItems = lines
            .GroupBy(l => l.ItemName)
            .Select(g => new TopItem(g.Key, g.Sum(x => x.Quantity), Money.Round(g.Sum(x => x.LineTotal))))
            .OrderByDescending(t => t.Revenue)
            .Take(7)
            .ToList();

        var hourly = completed
            .GroupBy(o => o.ClosedUtc?.ToLocalTime().Hour ?? o.OpenedUtc.ToLocalTime().Hour)
            .Select(g => new HourlyPoint(g.Key, Money.Round(g.Sum(o => o.GrandTotal)), g.Count()))
            .OrderBy(h => h.Hour)
            .ToList();

        var paymentMix = completed
            .SelectMany(o => o.Payments.Where(p => p.Status == PaymentStatus.Completed))
            .GroupBy(p => p.Method.ToString())
            .Select(g => new PaymentMixPoint(g.Key, Money.Round(g.Sum(p => p.Amount)), g.Count()))
            .OrderByDescending(p => p.Amount)
            .ToList();

        var trend = weekOrders
            .Where(o => o.Status == OrderStatus.Completed && o.ClosedUtc.HasValue)
            .GroupBy(o => DateOnly.FromDateTime(o.ClosedUtc!.Value.ToLocalTime()))
            .Select(g => new DailyPoint(g.Key, Money.Round(g.Sum(o => o.GrandTotal)), g.Count()))
            .OrderBy(d => d.Day)
            .ToList();

        var openOrders = todayOrders.Count(o => o.Status is OrderStatus.Open or OrderStatus.SentToKitchen or OrderStatus.Served);
        var openTables = _uow.Repository<RestaurantTable>().Query()
            .Count(t => t.BranchId == branchId && t.Status == TableStatus.Occupied && !t.IsDeleted);
        var lowStock = (await _uow.Inventory.GetLowStockAsync(branchId, ct)).Count;
        var kitchenQueue = _uow.Repository<OrderLine>().Query()
            .Count(l => !l.IsDeleted && !l.IsVoided &&
                        (l.KitchenStatus == KitchenItemStatus.Queued || l.KitchenStatus == KitchenItemStatus.Preparing));

        var marginPercent = revenue <= 0m ? 0m : PricingCalculator.MarginPercent(revenue, foodCost);

        return new DashboardSnapshot(
            today,
            Money.Round(revenue),
            Money.Round(revenueYesterday),
            completed.Count,
            completedYesterday.Count,
            completed.Count == 0 ? 0m : Money.Round(revenue / completed.Count),
            Money.Round(grossSubTotal),
            Money.Round(completed.Sum(o => o.DiscountTotal)),
            Money.Round(completed.Sum(o => o.TaxTotal)),
            Money.Round(foodCost),
            marginPercent,
            Money.Round(paymentMix.Sum(p => p.Amount)),
            topItems,
            hourly,
            paymentMix,
            trend,
            openOrders,
            openTables,
            kitchenQueue,
            lowStock);
    }

    /// <summary>Sales aggregation for an arbitrary window (used by the reports screen and AI).</summary>
    public async Task<SalesSummary> GetSalesSummaryAsync(Guid branchId, DateTime fromUtc, DateTime toUtcExclusive, CancellationToken ct = default)
    {
        var orders = await _uow.Orders.GetOrdersInRangeAsync(branchId, fromUtc, toUtcExclusive, ct);
        var completed = orders.Where(o => o.Status == OrderStatus.Completed).ToList();
        var lines = completed.SelectMany(o => o.Lines.Where(l => !l.IsVoided)).ToList();

        var byDay = completed
            .GroupBy(o => DateOnly.FromDateTime((o.ClosedUtc ?? o.OpenedUtc).ToLocalTime()))
            .Select(g => new DailyPoint(g.Key, Money.Round(g.Sum(o => o.GrandTotal)), g.Count()))
            .OrderBy(d => d.Day)
            .ToList();

        var byCategory = lines
            .GroupBy(l => l.CategoryName ?? "Uncategorised")
            .Select(g => new TopItem(g.Key, g.Sum(x => x.Quantity), Money.Round(g.Sum(x => x.LineTotal))))
            .OrderByDescending(c => c.Revenue)
            .ToList();

        return new SalesSummary(
            Money.Round(completed.Sum(o => o.GrandTotal)),
            completed.Count,
            completed.Count == 0 ? 0m : Money.Round(completed.Sum(o => o.GrandTotal) / completed.Count),
            Money.Round(completed.Sum(o => o.DiscountTotal)),
            Money.Round(completed.Sum(o => o.TaxTotal)),
            byDay,
            byCategory);
    }
}

public sealed record SalesSummary(
    decimal Revenue,
    int OrderCount,
    decimal AverageTicket,
    decimal Discounts,
    decimal Tax,
    IReadOnlyList<DailyPoint> Daily,
    IReadOnlyList<TopItem> ByCategory);
