using DineFlow.Application.Abstractions;
using DineFlow.Domain.Enums;

namespace DineFlow.AI.Intelligence;

public sealed record AnomalyFinding(
    string Category,
    string Title,
    string Detail,
    string Severity,
    decimal Score);

/// <summary>
/// Statistical signal detection over recent trading. Every rule is explainable in one sentence,
/// which is what makes an alert actionable on a busy floor.
/// </summary>
public sealed class AnomalyDetectionService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public AnomalyDetectionService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<List<AnomalyFinding>> DetectAsync(Guid branchId, int lookbackDays = 30, CancellationToken ct = default)
    {
        lookbackDays = Math.Clamp(lookbackDays, 10, 120);
        var today = _clock.Today;
        var from = today.AddDays(-lookbackDays).ToDateTime(TimeOnly.MinValue).ToUniversalTime();
        var to = today.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime();

        var orders = await _uow.Orders.GetOrdersInRangeAsync(branchId, from, to, ct);
        var completed = orders
            .Where(o => o.Status == OrderStatus.Completed && o.ClosedUtc.HasValue)
            .ToList();

        var findings = new List<AnomalyFinding>();
        if (completed.Count == 0) return findings;

        var daily = completed
            .GroupBy(o => DateOnly.FromDateTime(o.ClosedUtc!.Value.ToLocalTime()))
            .Select(g => new
            {
                Day = g.Key,
                Revenue = g.Sum(o => o.GrandTotal),
                Orders = g.Count(),
                Discounts = g.Sum(o => o.DiscountTotal),
                VoidedLines = g.Sum(o => o.Lines.Count(l => l.IsVoided)),
                Lines = g.Sum(o => o.Lines.Count)
            })
            .OrderBy(x => x.Day)
            .ToList();

        if (daily.Count >= 5)
        {
            var revenues = daily.Select(d => d.Revenue).ToList();
            var mean = revenues.Average();
            var std = StandardDeviation(revenues);
            var latest = daily[^1];

            if (std > 0m)
            {
                var z = (latest.Revenue - mean) / std;
                if (z <= -1.5m)
                {
                    findings.Add(new AnomalyFinding(
                        "Revenue",
                        $"Revenue dropped on {latest.Day:ddd dd MMM}",
                        $"Takings were {latest.Revenue:N0} against a {lookbackDays}-day average of {mean:N0} (z={z:0.0}). Check staffing, outages and weather before assuming demand fell.",
                        z <= -2.5m ? "High" : "Medium",
                        Math.Abs(z)));
                }
                else if (z >= 2.0m)
                {
                    findings.Add(new AnomalyFinding(
                        "Revenue",
                        $"Revenue spike on {latest.Day:ddd dd MMM}",
                        $"Takings were {latest.Revenue:N0} against an average of {mean:N0} (z={z:0.0}). Confirm stock cover for tomorrow and check kitchen ticket times.",
                        "Info",
                        z));
                }
            }

            var discountRate = mean <= 0m ? 0m : daily.Average(d => d.Discounts) / mean * 100m;
            if (discountRate >= 8m)
            {
                findings.Add(new AnomalyFinding(
                    "Discounts",
                    "Discount rate is running hot",
                    $"Discounts average {discountRate:0.0}% of revenue over the last {daily.Count} trading days. Above 8% usually means policy drift or staff discounting to close bills.",
                    discountRate >= 15m ? "High" : "Medium",
                    discountRate));
            }

            var voidRate = daily.Sum(d => d.Lines) == 0 ? 0m : (decimal)daily.Sum(d => d.VoidedLines) / daily.Sum(d => d.Lines) * 100m;
            if (voidRate >= 3m)
            {
                findings.Add(new AnomalyFinding(
                    "Operations",
                    "Void rate above threshold",
                    $"{voidRate:0.0}% of order lines were voided. Investigate whether the menu grid is misfiring or whether voids are being used to correct billing.",
                    voidRate >= 6m ? "High" : "Medium",
                    voidRate));
            }
        }

        // Kitchen latency: lines queued for too long are the single biggest guest-experience risk.
        var staleCutoff = _clock.UtcNow.AddMinutes(-25);
        var staleLines = _uow.Repository<Domain.Entities.OrderLine>().Query()
            .Count(l => !l.IsDeleted && !l.IsVoided &&
                        l.KitchenStatus == KitchenItemStatus.Queued &&
                        l.QueuedUtc != null &&
                        l.QueuedUtc < staleCutoff);

        if (staleLines > 0)
        {
            findings.Add(new AnomalyFinding(
                "Kitchen",
                $"{staleLines} ticket line(s) waiting over 25 minutes",
                "Open the kitchen display and re-sequence: long-waiting tables are the top cause of one-star reviews.",
                staleLines >= 5 ? "High" : "Medium",
                staleLines));
        }

        // Stock health feeds the same alert stream so the operator sees one list, not five.
        var lowStock = await _uow.Inventory.GetLowStockAsync(branchId, ct);
        var outOfStock = lowStock.Where(i => i.CurrentStock <= 0m).ToList();
        if (outOfStock.Count > 0)
        {
            findings.Add(new AnomalyFinding(
                "Inventory",
                $"{outOfStock.Count} ingredient(s) at zero on hand",
                $"Unavailable now: {string.Join(", ", outOfStock.Take(6).Select(i => i.Name))}. Recipes using these items cannot be sold reliably.",
                "High",
                outOfStock.Count));
        }

        return findings
            .OrderByDescending(f => SeverityRank(f.Severity))
            .ThenByDescending(f => f.Score)
            .ToList();
    }

    private static int SeverityRank(string severity) => severity switch
    {
        "High" => 3,
        "Medium" => 2,
        _ => 1
    };

    private static decimal StandardDeviation(List<decimal> values)
    {
        if (values.Count < 2) return 0m;
        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1);
        return (decimal)Math.Sqrt((double)variance);
    }
}
