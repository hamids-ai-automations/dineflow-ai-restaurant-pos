using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Services;
using DineFlow.Desktop.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.ViewModels;

public sealed class TableTile
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public int Seats { get; init; }
    public string ZoneName { get; init; } = "Main";
    public TableStatus Status { get; init; }
    public Guid? CurrentOrderId { get; init; }

    public string StatusText => Status switch
    {
        TableStatus.Available => "Available",
        TableStatus.Occupied => "Occupied",
        TableStatus.Reserved => "Reserved",
        _ => "Cleaning"
    };

    public string StatusColour => Status switch
    {
        TableStatus.Available => "#34D399",
        TableStatus.Occupied => "#F97316",
        TableStatus.Reserved => "#60A5FA",
        _ => "#94A3B8"
    };

    public string MetaText => $"{Seats} seats · {ZoneName}";
    public string ActionText => CurrentOrderId is null ? "Open bill" : "View bill";
}

/// <summary>Floor plan: the source of truth for which tables are trading right now.</summary>
public sealed class FloorViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private string _summary = "Loading floor…";
    private bool _isBusy;

    public FloorViewModel(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        OpenTableCommand = new AsyncRelayCommand(p => OpenTableAsync(p as TableTile), p => p is TableTile && !IsBusy);
        RefreshCommand = new AsyncRelayCommand(LoadAsync);

        AppEvents.OrdersChanged += OnOrdersChanged;
        _ = LoadAsync();
    }

    private void OnOrdersChanged() => _ = LoadAsync();

    public ObservableCollection<TableTile> Tables { get; } = new();
    public ICommand OpenTableCommand { get; }
    public ICommand RefreshCommand { get; }

    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var tables = await uow.Repository<RestaurantTable>().ListAsync(t => t.BranchId == AppSession.BranchId);
            var zones = await uow.Repository<Zone>().ListAsync(z => z.BranchId == AppSession.BranchId);
            var zoneNames = zones.ToDictionary(z => z.Id, z => z.Name);

            Tables.Clear();
            foreach (var table in tables.OrderBy(t => t.Name))
            {
                Tables.Add(new TableTile
                {
                    Id = table.Id,
                    Name = table.Name,
                    Seats = table.Seats,
                    Status = table.Status,
                    CurrentOrderId = table.CurrentOrderId,
                    ZoneName = table.ZoneId is { } zoneId && zoneNames.TryGetValue(zoneId, out var name) ? name : "Main"
                });
            }

            var occupied = Tables.Count(t => t.Status == TableStatus.Occupied);
            var available = Tables.Count(t => t.Status == TableStatus.Available);
            Summary = $"{Tables.Count} tables · {occupied} occupied · {available} available";
        }
        catch (Exception ex)
        {
            Summary = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenTableAsync(TableTile? table)
    {
        if (table is null) return;

        if (table.CurrentOrderId is { } existing)
        {
            AppEvents.RequestOpenOrder(existing);
            return;
        }

        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
            var result = await orders.CreateOrderAsync(AppSession.BranchId, OrderType.DineIn, table.Id,
                AppSession.EmployeeId, AppSession.EmployeeName, Math.Max(1, table.Seats));

            if (!result.Succeeded || result.Value is null)
            {
                Summary = result.Error ?? "The table could not be opened.";
                return;
            }

            AppEvents.RequestOpenOrder(result.Value.Id);
            await LoadAsync();
            AppEvents.NotifyOrdersChanged();
        }
        catch (Exception ex)
        {
            Summary = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
