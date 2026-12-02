using DineFlow.Application.Abstractions;
using DineFlow.Domain.Enums;

namespace DineFlow.AI.Intelligence;

public sealed record IngredientForecast(
    Guid IngredientId,
    string Name,
    string Unit,
    decimal CurrentStock,
    decimal AverageDailyUsage,
    decimal DaysOfCover,
    DateOnly? StockoutOn,
    decimal SuggestedOrderQuantity,
    decimal EstimatedCost,
    string Risk);

/// <summary>
/// Consumption-based stock projection. Usage is measured from real stock movements (recipe
/// deductions and recorded waste), so the projection stays honest after every service.
/// </summary>
public sealed class InventoryForecastService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public InventoryForecastService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<List<IngredientForecast>> ProjectAsync(
        Guid branchId,
        int lookbackDays = 28,
        int leadTimeDays = 2,
        int safetyDays = 3,
        CancellationToken ct = default)
    {
        lookbackDays = Math.Clamp(lookbackDays, 7, 90);
        var since = _clock.UtcNow.AddDays(-lookbackDays);

        var ingredients = await _uow.Repository<Domain.Entities.Ingredient>()
            .ListAsync(i => i.BranchId == branchId, ct);

        var movements = _uow.Repository<Domain.Entities.StockMovement>().Query()
            .Where(m => m.BranchId == branchId && m.OccurredUtc >= since)
            .ToList();

        var usageByIngredient = movements
            .Where(m => m.Type is StockMovementType.Consumption or StockMovementType.Waste or StockMovementType.TransferOut)
            .GroupBy(m => m.IngredientId)
            .ToDictionary(g => g.Key, g => Math.Abs(g.Sum(m => m.Quantity)));

        // Only count days the branch actually traded, otherwise a closed day dilutes the average.
        var tradingDays = movements
            .Select(m => DateOnly.FromDateTime(m.OccurredUtc.ToLocalTime()))
            .Distinct()
            .Count();
        var denominator = Math.Max(7, tradingDays);

        var results = new List<IngredientForecast>();
        foreach (var ingredient in ingredients)
        {
            var totalUsage = usageByIngredient.TryGetValue(ingredient.Id, out var usage) ? usage : 0m;
            var dailyUsage = totalUsage / denominator;

            var daysOfCover = dailyUsage <= 0m
                ? 999m
                : ingredient.CurrentStock / dailyUsage;

            DateOnly? stockout = daysOfCover >= 365m
                ? null
                : _clock.Today.AddDays((int)Math.Floor(daysOfCover));

            var targetStock = dailyUsage * (leadTimeDays + safetyDays);
            var suggested = Math.Max(0m, targetStock - ingredient.CurrentStock);
            if (ingredient.CurrentStock <= ingredient.MinimumStock && suggested < ingredient.ReorderQuantity)
                suggested = ingredient.ReorderQuantity;

            var risk = ingredient.CurrentStock <= 0m
                ? "Out of stock"
                : daysOfCover <= leadTimeDays
                    ? "Stockout before delivery"
                    : ingredient.CurrentStock <= ingredient.MinimumStock
                        ? "Below minimum"
                        : daysOfCover <= leadTimeDays + safetyDays
                            ? "Cover is thin"
                            : "Healthy";

            results.Add(new IngredientForecast(
                ingredient.Id,
                ingredient.Name,
                ingredient.Unit,
                Math.Round(ingredient.CurrentStock, 3),
                Math.Round(dailyUsage, 3),
                Math.Round(daysOfCover, 1),
                stockout,
                Math.Round(suggested, 2),
                Math.Round(suggested * ingredient.CostPerUnit, 2),
                risk));
        }

        return results
            .OrderBy(r => r.DaysOfCover)
            .ThenByDescending(r => r.EstimatedCost)
            .ToList();
    }
}
