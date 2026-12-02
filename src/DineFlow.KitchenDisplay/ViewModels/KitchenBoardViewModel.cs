using System.Collections.ObjectModel;
using System.Windows.Media;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Services;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using DineFlow.KitchenDisplay.Common;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.KitchenDisplay.ViewModels;

/// <summary>One kitchen line on the board: a single dish that has to be cooked, plated and bumped.</summary>
public sealed class KitchenTicketLine : ObservableObject
{
    private KitchenItemStatus _status;
    private double _elapsedMinutes;

    public Guid LineId { get; init; }
    public Guid OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string TableLabel { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public string? VariantName { get; init; }
    public string? Notes { get; init; }
    public string Section { get; init; } = "Kitchen";
    public decimal Quantity { get; init; }
    public DateTime? QueuedUtc { get; init; }

    public AsyncCommand StartCommand { get; init; } = null!;
    public AsyncCommand ReadyCommand { get; init; } = null!;
    public AsyncCommand RecallCommand { get; init; } = null!;
    public AsyncCommand BumpCommand { get; init; } = null!;

    public KitchenItemStatus Status
    {
        get => _status;
        set
        {
            if (!SetProperty(ref _status, value)) return;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusBrush));
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanReady));
            OnPropertyChanged(nameof(CanRecall));
        }
    }

    public double ElapsedMinutes
    {
        get => _elapsedMinutes;
        set
        {
            if (!SetProperty(ref _elapsedMinutes, value)) return;
            OnPropertyChanged(nameof(ElapsedText));
            OnPropertyChanged(nameof(AgeBrush));
            OnPropertyChanged(nameof(AgeLabel));
        }
    }

    public string TicketText => string.IsNullOrWhiteSpace(TableLabel) ? OrderNumber : $"{OrderNumber} · {TableLabel}";

    public string QuantityText => Quantity == 1m ? "1×" : $"{Quantity:0.##}×";

    public string TitleText => string.IsNullOrWhiteSpace(VariantName) ? ItemName : $"{ItemName} ({VariantName})";

    public string StatusText => Status switch
    {
        KitchenItemStatus.Queued => "Queued",
        KitchenItemStatus.Preparing => "Cooking",
        KitchenItemStatus.Ready => "Ready to pass",
        KitchenItemStatus.Served => "Served",
        _ => "Not sent"
    };

    public Brush StatusBrush => Status switch
    {
        KitchenItemStatus.Preparing => new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
        KitchenItemStatus.Ready => new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)),
        _ => new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
    };

    public bool CanStart => Status == KitchenItemStatus.Queued;
    public bool CanReady => Status is KitchenItemStatus.Queued or KitchenItemStatus.Preparing;
    public bool CanRecall => Status is KitchenItemStatus.Preparing or KitchenItemStatus.Ready;

    public string ElapsedText => ElapsedMinutes < 1 ? "<1 min" : $"{ElapsedMinutes:0} min";

    public string AgeLabel => Status == KitchenItemStatus.Ready
        ? "PLATED"
        : ElapsedMinutes >= 15 ? "LATE" : ElapsedMinutes >= 8 ? "WATCH" : "ONTIME";

    public Brush AgeBrush => Status == KitchenItemStatus.Ready
        ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
        : ElapsedMinutes >= 15
            ? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
            : ElapsedMinutes >= 8
                ? new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B))
                : new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
}

/// <summary>A station column on the board (Grill, Bar, Dessert ...).</summary>
public sealed class KitchenSectionGroup : ObservableObject
{
    public string Name { get; init; } = "Kitchen";
    public ObservableCollection<KitchenTicketLine> Lines { get; } = new();

    public string CountText => Lines.Count == 1 ? "1 dish" : $"{Lines.Count} dishes";
}

/// <summary>
/// Drives the kitchen display: pulls the branch queue, keeps elapsed times honest, and pushes
/// status changes back through <see cref="OrderService"/> so the POS sees them immediately.
/// </summary>
public sealed class KitchenBoardViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private readonly int _warningMinutes;
    private readonly int _lateMinutes;

    private string _statusMessage = "Waiting for the first ticket";
    private string _lastRefreshText = "not synced yet";
    private int _queuedCount;
    private int _preparingCount;
    private int _readyCount;
    private bool _isLoading;

    public ObservableCollection<KitchenSectionGroup> Sections { get; } = new();
    public ObservableCollection<string> Stations { get; } = new();

    public KitchenBoardViewModel(IServiceScopeFactory scopes, int warningMinutes = 8, int lateMinutes = 15)
    {
        _scopes = scopes;
        _warningMinutes = warningMinutes;
        _lateMinutes = lateMinutes;

        Stations.Add("All stations");
        SelectedStation = "All stations";
    }

    public AsyncCommand RefreshCommand => new(RefreshAsync);

    private string _selectedStation = "All stations";
    public string SelectedStation
    {
        get => _selectedStation;
        set
        {
            if (!SetProperty(ref _selectedStation, value)) return;
            _ = RefreshAsync();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string LastRefreshText
    {
        get => _lastRefreshText;
        set => SetProperty(ref _lastRefreshText, value);
    }

    public string BranchText => KitchenSession.BranchName;
    public string StationOperatorText => $"Station · {KitchenSession.EmployeeName}";

    public int QueuedCount
    {
        get => _queuedCount;
        set => SetProperty(ref _queuedCount, value);
    }

    public int PreparingCount
    {
        get => _preparingCount;
        set => SetProperty(ref _preparingCount, value);
    }

    public int ReadyCount
    {
        get => _readyCount;
        set => SetProperty(ref _readyCount, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            using var scope = _scopes.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var queue = await uow.Orders.GetKitchenQueueAsync(KitchenSession.BranchId);
            var openOrders = await uow.Orders.GetOpenOrdersAsync(KitchenSession.BranchId);
            var orderLookup = openOrders.ToDictionary(o => o.Id, o => o);

            var now = DateTime.UtcNow;
            var active = queue
                .Where(l => !l.IsVoided)
                .Where(l => l.KitchenStatus is KitchenItemStatus.Queued or KitchenItemStatus.Preparing or KitchenItemStatus.Ready)
                .ToList();

            var stationNames = active
                .Select(l => string.IsNullOrWhiteSpace(l.KitchenSection) ? "Kitchen" : l.KitchenSection)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var station in stationNames)
            {
                if (!Stations.Contains(station)) Stations.Add(station);
            }

            var filtered = SelectedStation == "All stations"
                ? active
                : active.Where(l => string.Equals(
                    string.IsNullOrWhiteSpace(l.KitchenSection) ? "Kitchen" : l.KitchenSection,
                    SelectedStation, StringComparison.OrdinalIgnoreCase)).ToList();

            Sections.Clear();

            foreach (var group in filtered
                         .GroupBy(l => string.IsNullOrWhiteSpace(l.KitchenSection) ? "Kitchen" : l.KitchenSection)
                         .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var section = new KitchenSectionGroup { Name = group.Key };

                foreach (var line in group
                             .OrderBy(l => l.QueuedUtc ?? DateTime.MaxValue)
                             .ThenBy(l => l.ItemName, StringComparer.OrdinalIgnoreCase))
                {
                    orderLookup.TryGetValue(line.OrderId, out var order);
                    var elapsed = line.QueuedUtc is null ? 0 : (now - line.QueuedUtc.Value).TotalMinutes;

                    section.Lines.Add(new KitchenTicketLine
                    {
                        LineId = line.Id,
                        OrderId = line.OrderId,
                        OrderNumber = order?.OrderNumber ?? "Ticket",
                        TableLabel = order?.TableName ?? (order?.Type == OrderType.Takeaway ? "Takeaway" : string.Empty),
                        ItemName = line.ItemName,
                        VariantName = line.VariantName,
                        Notes = line.Notes,
                        Section = section.Name,
                        Quantity = line.Quantity,
                        QueuedUtc = line.QueuedUtc,
                        Status = line.KitchenStatus,
                        ElapsedMinutes = elapsed,
                        StartCommand = new AsyncCommand(() => MoveAsync(line.Id, KitchenItemStatus.Preparing)),
                        ReadyCommand = new AsyncCommand(() => MoveAsync(line.Id, KitchenItemStatus.Ready)),
                        RecallCommand = new AsyncCommand(() => MoveAsync(line.Id, KitchenItemStatus.Queued)),
                        BumpCommand = new AsyncCommand(() => MoveAsync(line.Id, KitchenItemStatus.Served))
                    });
                }

                Sections.Add(section);
            }

            QueuedCount = active.Count(l => l.KitchenStatus == KitchenItemStatus.Queued);
            PreparingCount = active.Count(l => l.KitchenStatus == KitchenItemStatus.Preparing);
            ReadyCount = active.Count(l => l.KitchenStatus == KitchenItemStatus.Ready);

            StatusMessage = active.Count == 0
                ? "No open kitchen items — the pass is clear"
                : $"{active.Count} dish(es) on the board · {ReadyCount} waiting to be collected";

            LastRefreshText = $"synced {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Board refresh failed: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task MoveAsync(Guid lineId, KitchenItemStatus status)
    {
        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();

        var result = await orders.UpdateKitchenStatusAsync(lineId, status);
        if (!result.Succeeded)
        {
            StatusMessage = result.Error ?? "Kitchen update rejected";
            return;
        }

        StatusMessage = status switch
        {
            KitchenItemStatus.Preparing => "Cooking started",
            KitchenItemStatus.Ready => "Plated — waiting for the runner",
            KitchenItemStatus.Queued => "Line recalled to the queue",
            KitchenItemStatus.Served => "Bumped off the board",
            _ => "Kitchen status updated"
        };

        await RefreshAsync();
    }

    public int WarningMinutes => _warningMinutes;
    public int LateMinutes => _lateMinutes;
}
