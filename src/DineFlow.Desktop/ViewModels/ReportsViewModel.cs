using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Services;
using DineFlow.Desktop.Common;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.ViewModels;

public sealed class RangeOption
{
    public string Label { get; init; } = "Today";
    public int Days { get; init; } = 1;
    public override string ToString() => Label;
}

public sealed class KpiTile
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = "—";
    public string Hint { get; init; } = string.Empty;
    public string Accent { get; init; } = "#38BDF8";
}

public sealed class BarPoint
{
    public string Label { get; init; } = string.Empty;
    public decimal Value { get; init; }
    public double Height { get; init; }
    public string ValueText { get; init; } = string.Empty;
}

public sealed class RankRow
{
    public int Rank { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public decimal Revenue { get; init; }
    public string QuantityText => $"{Quantity:0.##} sold";
    public string RevenueText => $"{AppSession.CurrencySymbol} {Revenue:N0}";
}

/// <summary>Reporting surface built entirely from completed tickets.</summary>
public sealed class ReportsViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private RangeOption _range;
    private string _headline = "Loading report…";
    private bool _isBusy;

    public ReportsViewModel(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        Ranges = new ObservableCollection<RangeOption>
        {
            new() { Label = "Today", Days = 1 },
            new() { Label = "Last 7 days", Days = 7 },
            new() { Label = "Last 30 days", Days = 30 }
        };
        _range = Ranges[0];

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        _ = LoadAsync();
    }

    public ObservableCollection<RangeOption> Ranges { get; }
    public ObservableCollection<KpiTile> Kpis { get; } = new();
    public ObservableCollection<RankRow> TopItems { get; } = new();
    public ObservableCollection<BarPoint> Hourly { get; } = new();
    public ObservableCollection<BarPoint> Trend { get; } = new();
    public ObservableCollection<RankRow> PaymentMix { get; } = new();

    public ICommand RefreshCommand { get; }

    public RangeOption Range
    {
        get => _range;
        set
        {
            if (SetProperty(ref _range, value)) _ = LoadAsync();
        }
    }

    public string Headline { get => _headline; private set => SetProperty(ref _headline, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsService>();
            var clock = scope.ServiceProvider.GetRequiredService<IClock>();

            var toUtc = clock.UtcNow.AddMinutes(1);
            var fromUtc = clock.UtcNow.Date.AddDays(-(Range.Days - 1)).ToUniversalTime();
            var summary = await analytics.GetSalesSummaryAsync(AppSession.BranchId, fromUtc, toUtc);
            var today = await analytics.GetDashboardAsync(AppSession.BranchId);

            Headline = Range.Days == 1
                ? $"Trading today · {today.Day:dd MMM yyyy} · {today.OrderCount} tickets"
                : $"{Range.Label} · {summary.OrderCount} tickets · {summary.Revenue:N0} revenue";

            Kpis.Clear();
            Kpis.Add(new KpiTile { Label = "Revenue", Value = $"{AppSession.CurrencySymbol} {summary.Revenue:N0}", Hint = $"Avg ticket {AppSession.CurrencySymbol} {summary.AverageTicket:N0}" });
            Kpis.Add(new KpiTile { Label = "Orders", Value = summary.OrderCount.ToString(), Hint = $"{today.OpenOrders} still open", Accent = "#34D399" });
            Kpis.Add(new KpiTile { Label = "Discounts", Value = $"{AppSession.CurrencySymbol} {summary.Discounts:N0}", Hint = $"Tax {AppSession.CurrencySymbol} {summary.Tax:N0}", Accent = "#FBBF24" });
            Kpis.Add(new KpiTile { Label = "Gross margin", Value = $"{today.MarginPercent:0.#}%", Hint = $"Food cost {AppSession.CurrencySymbol} {today.FoodCost:N0}", Accent = "#A78BFA" });

            TopItems.Clear();
            var rank = 1;
            foreach (var item in today.TopItems.Take(8))
                TopItems.Add(new RankRow { Rank = rank++, Name = item.Name, Quantity = item.Quantity, Revenue = item.Revenue });

            Hourly.Clear();
            var peak = Math.Max(1m, today.HourlySales.Count == 0 ? 1m : today.HourlySales.Max(h => h.Revenue));
            foreach (var point in today.HourlySales)
            {
                Hourly.Add(new BarPoint
                {
                    Label = $"{point.Hour:00}",
                    Value = point.Revenue,
                    Height = (double)(point.Revenue / peak) * 120,
                    ValueText = $"{point.Revenue:N0}"
                });
            }

            Trend.Clear();
            var trendPeak = Math.Max(1m, summary.Daily.Count == 0 ? 1m : summary.Daily.Max(d => d.Revenue));
            foreach (var point in summary.Daily)
            {
                Trend.Add(new BarPoint
                {
                    Label = point.Day.ToString("dd MMM"),
                    Value = point.Revenue,
                    Height = (double)(point.Revenue / trendPeak) * 120,
                    ValueText = $"{point.Revenue:N0}"
                });
            }

            PaymentMix.Clear();
            var mixRank = 1;
            foreach (var slice in today.PaymentMix.OrderByDescending(p => p.Amount))
                PaymentMix.Add(new RankRow { Rank = mixRank++, Name = slice.Method, Quantity = slice.Count, Revenue = slice.Amount });
        }
        catch (Exception ex)
        {
            Headline = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
