using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DineFlow.AI.Abstractions;
using DineFlow.AI.Intelligence;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Services;
using DineFlow.Domain.Entities;

namespace DineFlow.AI.Copilot;

/// <summary>
/// The Restaurant Copilot. It answers questions about today's service, stock, menu profitability and
/// demand. Analytics are computed locally and deterministically; a language model is used only to
/// phrase the answer and is fed nothing but the verified fact sheet.
/// </summary>
public sealed class RestaurantCopilot : IRestaurantCopilot
{
    private readonly IUnitOfWork _uow;
    private readonly AnalyticsService _analytics;
    private readonly InventoryForecastService _inventoryForecast;
    private readonly SalesForecastService _salesForecast;
    private readonly MenuEngineeringService _menuEngineering;
    private readonly AnomalyDetectionService _anomalies;
    private readonly ILanguageModel _languageModel;
    private readonly IClock _clock;

    public RestaurantCopilot(
        IUnitOfWork uow,
        AnalyticsService analytics,
        InventoryForecastService inventoryForecast,
        SalesForecastService salesForecast,
        MenuEngineeringService menuEngineering,
        AnomalyDetectionService anomalies,
        ILanguageModel languageModel,
        IClock clock)
    {
        _uow = uow;
        _analytics = analytics;
        _inventoryForecast = inventoryForecast;
        _salesForecast = salesForecast;
        _menuEngineering = menuEngineering;
        _anomalies = anomalies;
        _languageModel = languageModel;
        _clock = clock;
    }

    public async Task<CopilotAnswer> AskAsync(CopilotRequest request, CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var intent = IntentClassifier.Classify(request.Question);
        var facts = await BuildFactsAsync(request.BranchId, intent, ct);

        var (baseline, insights, actions) = Compose(intent, facts);

        var usedModel = false;
        var answer = baseline;
        string? warning = null;

        if (_languageModel.IsAvailable)
        {
            var llmRequest = new LlmRequest(
                CopilotPrompts.System,
                new[]
                {
                    new LlmMessage("user",
                        $"Manager question: {request.Question?.Trim()}\n\n{facts.ToPromptText()}\n\n" +
                        $"Local analysis to base the answer on:\n{baseline}")
                },
                Temperature: 0.2,
                MaxTokens: 420);

            var response = await _languageModel.CompleteAsync(llmRequest, ct);
            if (response.Success)
            {
                usedModel = true;
                answer = response.Text;
            }
            else
            {
                warning = response.Error;
            }

            stopwatch.Stop();
            await LogAsync(request, intent, answer, response, stopwatch.ElapsedMilliseconds, ct);
        }
        else
        {
            stopwatch.Stop();
            await LogAsync(request, intent, answer, LlmResponse.Fail("offline"), stopwatch.ElapsedMilliseconds, ct);
            warning = "Running offline: answers come from local analytics only.";
        }

        return new CopilotAnswer(
            answer,
            insights,
            actions,
            intent.ToString(),
            usedModel,
            _languageModel.IsAvailable ? _languageModel.ProviderName : "offline",
            (int)stopwatch.ElapsedMilliseconds,
            warning);
    }

    public async Task<CopilotAnswer> GetDailyBriefingAsync(Guid branchId, CancellationToken ct = default) =>
        await AskAsync(new CopilotRequest(branchId, "Give me the daily briefing: sales today, the biggest risk and what to do next."), ct);

    private async Task<CopilotFactSheet> BuildFactsAsync(Guid branchId, CopilotIntent intent, CancellationToken ct)
    {
        var dashboard = await _analytics.GetDashboardAsync(branchId, ct);

        List<ForecastPoint> forecast = new();
        List<IngredientForecast> stock = new();
        List<MenuEngineeringItem> menu = new();
        List<AnomalyFinding> anomalies = new();

        switch (intent)
        {
            case CopilotIntent.Forecast:
            case CopilotIntent.Staffing:
                forecast = await _salesForecast.ForecastAsync(branchId, 7, 56, ct);
                stock = await _inventoryForecast.ProjectAsync(branchId, ct: ct);
                break;

            case CopilotIntent.LowStock:
            case CopilotIntent.Reorder:
            case CopilotIntent.Waste:
                stock = await _inventoryForecast.ProjectAsync(branchId, ct: ct);
                break;

            case CopilotIntent.MenuPerformance:
            case CopilotIntent.TopItems:
            case CopilotIntent.Marketing:
                menu = await _menuEngineering.AnalyzeAsync(branchId, 30, ct);
                break;

            case CopilotIntent.Anomalies:
                anomalies = await _anomalies.DetectAsync(branchId, 30, ct);
                stock = await _inventoryForecast.ProjectAsync(branchId, ct: ct);
                break;

            case CopilotIntent.RevenueTrend:
                forecast = await _salesForecast.ForecastAsync(branchId, 3, 56, ct);
                anomalies = await _anomalies.DetectAsync(branchId, 30, ct);
                break;

            case CopilotIntent.General:
                anomalies = await _anomalies.DetectAsync(branchId, 30, ct);
                stock = await _inventoryForecast.ProjectAsync(branchId, ct: ct);
                break;
        }

        return new CopilotFactSheet
        {
            Dashboard = dashboard,
            Forecast = forecast,
            Stock = stock,
            Menu = menu,
            Anomalies = anomalies
        };
    }

    private (string Text, List<CopilotInsight> Insights, List<CopilotAction> Actions) Compose(CopilotIntent intent, CopilotFactSheet facts)
    {
        var d = facts.Dashboard;
        var insights = new List<CopilotInsight>();
        var actions = new List<CopilotAction>();
        var sb = new StringBuilder();

        var delta = d.RevenueYesterday <= 0m
            ? 0m
            : (d.Revenue - d.RevenueYesterday) / d.RevenueYesterday * 100m;

        switch (intent)
        {
            case CopilotIntent.SalesToday:
            case CopilotIntent.General:
                sb.Append($"Today you have taken {d.Revenue:N0} from {d.OrderCount} completed bills, averaging {d.AverageTicket:N0} per bill. ");
                sb.Append(d.RevenueYesterday <= 0m
                    ? "There is no comparable trading data for yesterday yet. "
                    : $"Yesterday finished at {d.RevenueYesterday:N0}, so you are {(delta >= 0 ? "up" : "down")} {Math.Abs(delta):0.#}%. ");
                if (delta <= -10m)
                    insights.Add(new CopilotInsight("Revenue", $"Takings are {Math.Abs(delta):0.#}% behind yesterday at the same point.", "Warning"));
                if (d.KitchenQueue > 0)
                    sb.Append($"{d.KitchenQueue} line(s) are still with the kitchen, and {d.OpenTableCount} tables are occupied. ");
                if (d.LowStockCount > 0)
                    sb.Append($"{d.LowStockCount} ingredient(s) are at or below their minimum level.");
                actions.Add(new CopilotAction("open-dashboard", "Open dashboard"));
                break;

            case CopilotIntent.RevenueTrend:
                sb.Append($"Today: {d.Revenue:N0} from {d.OrderCount} bills. Seven-day trend: ");
                sb.Append(facts.Dashboard.Trend.Count == 0
                    ? "not enough history recorded yet. "
                    : string.Join(", ", d.Trend.Select(t => $"{t.Day:ddd} {t.Revenue:N0}")) + ". ");
                if (facts.Forecast.Count > 0)
                    sb.Append($"Next three days are projected at {string.Join(", ", facts.Forecast.Take(3).Select(f => $"{f.Day:ddd} {f.PredictedRevenue:N0}"))}. ");
                actions.Add(new CopilotAction("open-reports", "Open sales reports"));
                break;

            case CopilotIntent.TopItems:
                if (d.TopItems.Count == 0)
                {
                    sb.Append("No completed bills yet today, so there is no seller ranking to report.");
                }
                else
                {
                    sb.Append("Today's strongest sellers by revenue: ");
                    sb.Append(string.Join(", ", d.TopItems.Take(5).Select((t, i) => $"{i + 1}. {t.Name} ({t.Quantity:0.##} sold, {t.Revenue:N0})")));
                    sb.Append('.');
                    insights.Add(new CopilotInsight("Top seller", $"{d.TopItems[0].Name} leads with {d.TopItems[0].Revenue:N0}.", "Info"));
                }
                actions.Add(new CopilotAction("open-reports", "Open item report"));
                break;

            case CopilotIntent.LowStock:
                sb.Append(LowStockSentence(facts, out var lowInsights));
                insights.AddRange(lowInsights);
                actions.Add(new CopilotAction("open-inventory", "Open inventory"));
                break;

            case CopilotIntent.Reorder:
                sb.Append(ReorderSentence(facts, out var reorderInsights, out var draft));
                insights.AddRange(reorderInsights);
                actions.Add(new CopilotAction("create-purchase-order", "Review purchase order draft", draft, RequiresApproval: true));
                break;

            case CopilotIntent.Waste:
                sb.Append(facts.Stock.Count == 0
                    ? "No stock movements have been recorded yet, so waste cannot be measured."
                    : $"Based on recorded movements the thinnest covers are {string.Join(", ", facts.Stock.Take(3).Select(s => $"{s.Name} ({s.DaysOfCover:0.#} days)"))}. Log waste from the inventory screen so the food-cost figure stays accurate.");
                actions.Add(new CopilotAction("open-inventory", "Record waste"));
                break;

            case CopilotIntent.Forecast:
                sb.Append(facts.Forecast.Count == 0
                    ? "There is not enough history to forecast yet; you need at least a few days of completed bills."
                    : "Demand outlook: " + string.Join("; ", facts.Forecast.Select(f => $"{f.Day:ddd dd MMM} about {f.PredictedRevenue:N0} ({f.Low:N0}-{f.High:N0})")) + ". ");
                if (facts.Forecast.Count > 0)
                {
                    var peak = facts.Forecast.OrderByDescending(f => f.PredictedRevenue).First();
                    sb.Append($"The busiest day is expected to be {peak.Day:dddd}. ");
                    insights.Add(new CopilotInsight("Forecast peak", $"{peak.Day:dddd} at roughly {peak.PredictedRevenue:N0}. Base: {peak.Driver}.", "Info"));
                }
                if (facts.Stock.Count > 0)
                {
                    var risky = facts.Stock.Where(s => s.DaysOfCover <= 3m).Take(4).Select(s => s.Name).ToList();
                    if (risky.Count > 0) sb.Append($"Stock that will not cover that demand: {string.Join(", ", risky)}. ");
                }
                actions.Add(new CopilotAction("open-reports", "Open forecast"));
                break;

            case CopilotIntent.MenuPerformance:
                if (facts.Menu.Count == 0)
                {
                    sb.Append("No completed bills in the last 30 days, so the menu matrix has nothing to score yet.");
                }
                else
                {
                    var stars = facts.Menu.Where(m => m.Quadrant == MenuQuadrant.Star).Take(3).ToList();
                    var plow = facts.Menu.Where(m => m.Quadrant == MenuQuadrant.Plowhorse).Take(3).ToList();
                    var dogs = facts.Menu.Where(m => m.Quadrant == MenuQuadrant.Dog).Take(3).ToList();

                    sb.Append($"Menu matrix over the last 30 days. Stars: {(stars.Count == 0 ? "none yet" : string.Join(", ", stars.Select(s => s.Name)))}. ");
                    sb.Append($"Plowhorses (popular, thin margin): {(plow.Count == 0 ? "none" : string.Join(", ", plow.Select(p => p.Name)))}. ");
                    sb.Append($"Dogs (weak sales and weak margin): {(dogs.Count == 0 ? "none" : string.Join(", ", dogs.Select(x => x.Name)))}. ");

                    foreach (var item in stars.Concat(plow).Take(3))
                        insights.Add(new CopilotInsight(item.Name, $"{item.Quadrant}: {item.Recommendation}", item.Quadrant == MenuQuadrant.Star ? "Info" : "Warning"));
                }
                actions.Add(new CopilotAction("open-menu-engineering", "Open menu engineering"));
                break;

            case CopilotIntent.Staffing:
                if (d.HourlySales.Count == 0)
                {
                    sb.Append("No hourly sales recorded today, so a staffing call cannot be made yet.");
                }
                else
                {
                    var peak = d.HourlySales.OrderByDescending(h => h.Revenue).First();
                    var quiet = d.HourlySales.OrderBy(h => h.Revenue).First();
                    sb.Append($"Peak trading hour today is {peak.Hour:00}:00 with {peak.Revenue:N0} across {peak.Orders} bills; the quietest is {quiet.Hour:00}:00 at {quiet.Revenue:N0}. ");
                    sb.Append($"Plan your strongest server on {peak.Hour:00}:00 and stagger breaks through the {quiet.Hour:00}:00 window. ");
                    if (facts.Forecast.Count > 1)
                        sb.Append($"Tomorrow is projected at {facts.Forecast[0].PredictedRevenue:N0}.");
                    insights.Add(new CopilotInsight("Peak hour", $"{peak.Hour:00}:00 is your busiest hour today.", "Info"));
                }
                actions.Add(new CopilotAction("open-reports", "Open hourly report"));
                break;

            case CopilotIntent.Marketing:
                if (facts.Menu.Count == 0)
                {
                    sb.Append("There is not enough sales history to build a promotion yet.");
                }
                else
                {
                    var hero = facts.Menu.OrderByDescending(m => m.Revenue).First();
                    var puzzle = facts.Menu.FirstOrDefault(m => m.Quadrant == MenuQuadrant.Puzzle);
                    sb.Append($"Promote {hero.Name}: it already earns {hero.Revenue:N0} with a {hero.UnitMargin:N0} unit margin. ");
                    if (puzzle is not null)
                        sb.Append($"{puzzle.Name} earns well but sells rarely, so pair it with {hero.Name} as a combo instead of discounting it. ");
                    sb.Append("Avoid discounting stars; discount puzzles only to drive trial.");
                }
                actions.Add(new CopilotAction("open-marketing", "Open marketing suggestions"));
                break;

            case CopilotIntent.Anomalies:
                if (facts.Anomalies.Count == 0)
                {
                    sb.Append("No statistical anomalies in the last 30 days: revenue, discount rate and void rate are all inside their normal bands.");
                }
                else
                {
                    sb.Append("Signals worth a look: ");
                    sb.Append(string.Join(" | ", facts.Anomalies.Take(4).Select(a => $"{a.Title} - {a.Detail}")));
                    insights.AddRange(facts.Anomalies.Take(4).Select(a => new CopilotInsight(a.Title, a.Detail, a.Severity)));
                }
                actions.Add(new CopilotAction("open-alerts", "Open alert centre"));
                break;

            default:
                sb.Append($"Today's revenue is {d.Revenue:N0} from {d.OrderCount} bills, average ticket {d.AverageTicket:N0}. Ask me about stock, tomorrow's demand, menu margins or anything that looks off.");
                break;
        }

        return (sb.ToString().Trim(), insights, actions);
    }

    private static string LowStockSentence(CopilotFactSheet facts, out List<CopilotInsight> insights)
    {
        insights = new List<CopilotInsight>();
        if (facts.Stock.Count == 0) return "No ingredient records found for this branch.";

        var critical = facts.Stock.Where(s => s.DaysOfCover <= 2m).Take(5).ToList();
        var belowMin = facts.Stock.Where(s => s.CurrentStock <= 0m).ToList();

        if (critical.Count == 0)
            return "Nothing is critical: every ingredient has at least two days of cover at current usage.";

        foreach (var item in critical)
            insights.Add(new CopilotInsight(item.Name, $"{item.CurrentStock:0.##}{item.Unit} left, about {item.DaysOfCover:0.#} days of cover. {item.Risk}.", item.DaysOfCover <= 1m ? "High" : "Warning"));

        var sentence = new StringBuilder();
        sentence.Append($"{critical.Count} ingredient(s) will run out within two days: ");
        sentence.Append(string.Join(", ", critical.Select(s => $"{s.Name} ({s.CurrentStock:0.##}{s.Unit}, {s.DaysOfCover:0.#}d)")));
        sentence.Append('.');
        if (belowMin.Count > 0) sentence.Append($" Already at zero: {string.Join(", ", belowMin.Select(s => s.Name))}.");
        return sentence.ToString();
    }

    private static string ReorderSentence(CopilotFactSheet facts, out List<CopilotInsight> insights, out string draftJson)
    {
        insights = new List<CopilotInsight>();
        var needed = facts.Stock.Where(s => s.SuggestedOrderQuantity > 0m).Take(12).ToList();

        var draft = new
        {
            generatedUtc = DateTime.UtcNow,
            lines = needed.Select(s => new
            {
                ingredientId = s.IngredientId,
                name = s.Name,
                quantity = s.SuggestedOrderQuantity,
                unit = s.Unit,
                estimatedCost = s.EstimatedCost
            })
        };
        draftJson = JsonSerializer.Serialize(draft);

        if (needed.Count == 0)
            return "Stock levels cover expected demand: there is nothing to reorder today.";

        foreach (var item in needed.Take(5))
            insights.Add(new CopilotInsight(item.Name, $"Order {item.SuggestedOrderQuantity:0.##}{item.Unit} (approx {item.EstimatedCost:N0}).", item.DaysOfCover <= 2m ? "High" : "Info"));

        var total = needed.Sum(s => s.EstimatedCost);
        return $"A reorder of {needed.Count} item(s) is suggested, about {total:N0} in purchase value at current costs. " +
               $"Largest gaps: {string.Join(", ", needed.OrderByDescending(s => s.EstimatedCost).Take(4).Select(s => $"{s.Name} {s.SuggestedOrderQuantity:0.##}{s.Unit}"))}. " +
               "The draft is ready for review - nothing is sent to a supplier until you approve it.";
    }

    private async Task LogAsync(CopilotRequest request, CopilotIntent intent, string answer, LlmResponse response, long latencyMs, CancellationToken ct)
    {
        try
        {
            var cost = (response.TokensIn / 1000m) * 0.0005m + (response.TokensOut / 1000m) * 0.0015m;

            await _uow.Repository<AiInteractionLog>().AddAsync(new AiInteractionLog
            {
                BranchId = request.BranchId,
                Feature = $"copilot:{intent}",
                Provider = _languageModel.ProviderName,
                Model = _languageModel.ModelName,
                Prompt = Truncate(request.Question ?? string.Empty, 500),
                Response = Truncate(answer, 2000),
                TokensIn = response.TokensIn,
                TokensOut = response.TokensOut,
                EstimatedCostUsd = Math.Round(cost, 6),
                LatencyMs = (int)latencyMs,
                Success = response.Success,
                IsSimulated = !response.Success,
                Error = response.Error,
                EmployeeName = request.EmployeeName
            }, ct);

            await _uow.SaveChangesAsync(ct);
        }
        catch
        {
            // Telemetry must never break a conversation.
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
