using DineFlow.Application.Abstractions;
using DineFlow.Domain.Enums;

namespace DineFlow.AI.Intelligence;

public sealed record ForecastPoint(
    DateOnly Day,
    string Weekday,
    decimal PredictedRevenue,
    decimal Low,
    decimal High,
    int PredictedOrders,
    string Driver);

/// <summary>
/// Revenue forecast built on weekday seasonality plus a linear trend over the recent window.
/// This is a transparent statistical baseline - no black box - and it degrades gracefully when
/// there is not enough history (the <c>Driver</c> field tells the UI why).
/// </summary>
public sealed class SalesForecastService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public SalesForecastService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<List<ForecastPoint>> ForecastAsync(
        Guid branchId,
        int horizonDays = 7,
        int historyDays = 56,
        CancellationToken ct = default)
    {
        horizonDays = Math.Clamp(horizonDays, 1, 30);
        historyDays = Math.Clamp(historyDays, 14, 180);

        var today = _clock.Today;
        var from = today.AddDays(-historyDays).ToDateTime(TimeOnly.MinValue).ToUniversalTime();
        var to = today.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime();

        var orders = await _uow.Orders.GetOrdersInRangeAsync(branchId, from, to, ct);
        var daily = orders
            .Where(o => o.Status == OrderStatus.Completed)
            .GroupBy(o => DateOnly.FromDateTime((o.ClosedUtc ?? o.OpenedUtc).ToLocalTime()))
            .ToDictionary(g => g.Key, g => (Revenue: g.Sum(o => o.GrandTotal), Count: g.Count()));

        var points = new List<ForecastPoint>();
        if (daily.Count == 0)
        {
            for (var i = 1; i <= horizonDays; i++)
            {
                var day = today.AddDays(i);
                points.Add(new ForecastPoint(day, day.DayOfWeek.ToString(), 0m, 0m, 0m, 0, "No sales history"));
            }
            return points;
        }

        var allRevenue = daily.Values.Select(v => v.Revenue).ToList();
        var overallMean = allRevenue.Average();
        var stdDev = allRevenue.Count > 1 ? StandardDeviation(allRevenue) : 0m;

        // Weekday profile: fall back to the overall mean when a weekday has no samples.
        var byWeekday = daily
            .GroupBy(kv => kv.Key.DayOfWeek)
            .ToDictionary(g => g.Key, g => g.Average(x => x.Value.Revenue));

        var trendFactor = ComputeTrendFactor(daily);

        for (var i = 1; i <= horizonDays; i++)
        {
            var day = today.AddDays(i);
            var baseValue = byWeekday.TryGetValue(day.DayOfWeek, out var weekdayMean)
                ? weekdayMean
                : overallMean;

            var predicted = Math.Max(0m, baseValue * trendFactor);
            var spread = stdDev * 0.6m;

            var weekdayCount = daily.Count(kv => kv.Key.DayOfWeek == day.DayOfWeek);
            var driver = weekdayCount >= 3
                ? $"{day.DayOfWeek} average of the last {weekdayCount} matching days"
                : "Blended average (limited history for this weekday)";

            if (Math.Abs(trendFactor - 1m) > 0.02m)
                driver += $", trend {(trendFactor > 1m ? "+" : "-")}{Math.Abs(trendFactor - 1m) * 100m:0.#}%";

            var predictedOrders = overallMean <= 0m
                ? 0
                : (int)Math.Round(predicted / Math.Max(1m, daily.Values.Average(v => v.Revenue / Math.Max(1, v.Count))));

            points.Add(new ForecastPoint(
                day,
                day.DayOfWeek.ToString(),
                Math.Round(predicted, 0),
                Math.Round(Math.Max(0m, predicted - spread), 0),
                Math.Round(predicted + spread, 0),
                Math.Max(0, predictedOrders),
                driver));
        }

        return points;
    }

    /// <summary>Least-squares slope over the last 14 days expressed as a multiplier around 1.0.</summary>
    private static decimal ComputeTrendFactor(Dictionary<DateOnly, (decimal Revenue, int Count)> daily)
    {
        var ordered = daily.OrderBy(kv => kv.Key).ToList();
        if (ordered.Count < 4) return 1m;

        var window = ordered.TakeLast(14).ToList();
        var n = window.Count;
        var xs = Enumerable.Range(0, n).Select(i => (decimal)i).ToArray();
        var ys = window.Select(kv => kv.Value.Revenue).ToArray();

        var meanX = xs.Average();
        var meanY = ys.Average();
        if (meanY <= 0m) return 1m;

        var numerator = xs.Select((x, i) => (x - meanX) * (ys[i] - meanY)).Sum();
        var denominator = xs.Sum(x => (x - meanX) * (x - meanX));
        if (denominator == 0m) return 1m;

        var slope = numerator / denominator;
        var dailyDrift = slope / meanY;

        // Cap the drift so a single outlier week cannot distort the schedule.
        var capped = Math.Clamp(dailyDrift, -0.05m, 0.05m);
        return 1m + capped * 7m;
    }

    private static decimal StandardDeviation(List<decimal> values)
    {
        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / Math.Max(1, values.Count - 1);
        return (decimal)Math.Sqrt((double)variance);
    }
}
