using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Security;
using DineFlow.Application.Services;
using DineFlow.Desktop.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.ViewModels;

public sealed class CategoryTile
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Colour { get; init; } = "#38BDF8";
    public override string ToString() => Name;
}

public sealed class MenuItemTile
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string Section { get; init; } = "Kitchen";
    public decimal Price { get; init; }
    public string PriceText => $"{AppSession.CurrencySymbol} {Price:N0}";
    public string Initials => Name.Length <= 2 ? Name.ToUpperInvariant() : Name[..2].ToUpperInvariant();
}

public sealed class OrderLineRow
{
    public Guid LineId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal LineTotal { get; init; }
    public string Status { get; init; } = string.Empty;
    public bool IsVoided { get; init; }
    public string QuantityText => $"{Quantity:0.##}x";
    public string TotalText => $"{(IsVoided ? 0m : LineTotal):N0}";
}

/// <summary>
/// Drives the point of sale. All money maths is delegated to the application layer (OrderService →
/// PricingCalculator); this class only orchestrates calls and formats the result for the screen.
/// </summary>
public sealed class PosViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private Guid? _orderId;

    private string _orderNumber = "No open bill";
    private string _orderSubtitle = "Pick a menu item to start";
    private string _statusMessage = "Ready";
    private string _tableLabel = "Counter";
    private decimal _subTotal;
    private decimal _taxTotal;
    private decimal _discountTotal;
    private decimal _grandTotal;
    private decimal _paidTotal;
    private bool _isBusy;
    private CategoryTile? _selectedCategory;

    public PosViewModel(IServiceScopeFactory scopes)
    {
        _scopes = scopes;

        AddItemCommand = new AsyncRelayCommand(p => AddItemAsync(p as MenuItemTile), p => p is MenuItemTile);
        IncreaseCommand = new AsyncRelayCommand(p => ChangeQuantityAsync(p as OrderLineRow, +1), p => p is OrderLineRow);
        DecreaseCommand = new AsyncRelayCommand(p => ChangeQuantityAsync(p as OrderLineRow, -1), p => p is OrderLineRow);
        VoidLineCommand = new AsyncRelayCommand(p => VoidLineAsync(p as OrderLineRow), p => p is OrderLineRow);
        SendToKitchenCommand = new AsyncRelayCommand(SendToKitchenAsync, () => OrderId.HasValue);
        NewOrderCommand = new AsyncRelayCommand(() => CreateOrderAsync(OrderType.DineIn));
        RefreshCommand = new AsyncRelayCommand(InitializeAsync);

        _ = InitializeAsync();
    }

    public Guid? OrderId
    {
        get => _orderId;
        private set
        {
            _orderId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOrder));
            // Commands whose CanExecute depends on the open ticket must be re-queried,
            // otherwise "Send to kitchen" stays greyed out after a bill is loaded.
            (SendToKitchenCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public bool HasOrder => _orderId.HasValue;

    public ObservableCollection<CategoryTile> Categories { get; } = new();
    public ObservableCollection<MenuItemTile> Items { get; } = new();
    public ObservableCollection<OrderLineRow> Lines { get; } = new();

    public ICommand AddItemCommand { get; }
    public ICommand IncreaseCommand { get; }
    public ICommand DecreaseCommand { get; }
    public ICommand VoidLineCommand { get; }
    public ICommand SendToKitchenCommand { get; }
    public ICommand NewOrderCommand { get; }
    public ICommand RefreshCommand { get; }

    public CategoryTile? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value)) ApplyFilter();
        }
    }

    public string OrderNumber { get => _orderNumber; private set => SetProperty(ref _orderNumber, value); }
    public string OrderSubtitle { get => _orderSubtitle; private set => SetProperty(ref _orderSubtitle, value); }
    public string TableLabel { get => _tableLabel; private set => SetProperty(ref _tableLabel, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public decimal SubTotal { get => _subTotal; private set { if (SetProperty(ref _subTotal, value)) OnPropertyChanged(nameof(SubTotalText)); } }
    public decimal TaxTotal { get => _taxTotal; private set { if (SetProperty(ref _taxTotal, value)) OnPropertyChanged(nameof(TaxTotalText)); } }
    public decimal DiscountTotal { get => _discountTotal; private set { if (SetProperty(ref _discountTotal, value)) OnPropertyChanged(nameof(DiscountTotalText)); } }
    public decimal GrandTotal { get => _grandTotal; private set { if (SetProperty(ref _grandTotal, value)) OnPropertyChanged(nameof(GrandTotalText)); } }
    public decimal PaidTotal { get => _paidTotal; private set { if (SetProperty(ref _paidTotal, value)) OnPropertyChanged(nameof(BalanceText)); } }
    public decimal BalanceDue => Math.Max(0m, GrandTotal - PaidTotal);

    public string SubTotalText => $"{AppSession.CurrencySymbol} {SubTotal:N2}";
    public string TaxTotalText => $"{AppSession.CurrencySymbol} {TaxTotal:N2}";
    public string DiscountTotalText => $"-{AppSession.CurrencySymbol} {DiscountTotal:N2}";
    public string GrandTotalText => $"{AppSession.CurrencySymbol} {GrandTotal:N2}";
    public string BalanceText => $"{AppSession.CurrencySymbol} {BalanceDue:N2}";

    // ---------------------------------------------------------------- catalogue

    public async Task InitializeAsync()
    {
        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var menu = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().Menu.GetFullMenuAsync(AppSession.BranchId);

            var previous = SelectedCategory?.Id;
            Categories.Clear();
            var all = new CategoryTile { Id = Guid.Empty, Name = "All items", Colour = "#94A3B8" };
            Categories.Add(all);
            foreach (var c in menu.Select(m => new { m.CategoryId, Name = m.Category?.Name ?? "Menu" })
                         .GroupBy(x => x.CategoryId).Select(g => new CategoryTile { Id = g.Key, Name = g.First().Name }))
                Categories.Add(c);

            var tiles = menu.Where(m => m.IsActive && m.IsAvailable)
                .Select(m => new MenuItemTile
                {
                    Id = m.Id,
                    Name = m.Name,
                    CategoryName = m.Category?.Name ?? "Menu",
                    Section = m.KitchenSection,
                    Price = m.Price
                }).ToList();

            Items.Clear();
            foreach (var t in tiles) Items.Add(t);
            _allItems = tiles;

            SelectedCategory = Categories.FirstOrDefault(c => c.Id == previous) ?? all;
            StatusMessage = $"{tiles.Count} sellable items loaded";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private List<MenuItemTile> _allItems = new();

    private void ApplyFilter()
    {
        Items.Clear();
        var filtered = SelectedCategory is null || SelectedCategory.Id == Guid.Empty
            ? _allItems
            : _allItems.Where(i => string.Equals(i.CategoryName, SelectedCategory.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var item in filtered) Items.Add(item);
    }

    // ---------------------------------------------------------------- tickets

    public async Task CreateOrderAsync(OrderType type, Guid? tableId = null, int guestCount = 1)
    {
        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
            var result = await orders.CreateOrderAsync(AppSession.BranchId, type, tableId, AppSession.EmployeeId,
                AppSession.EmployeeName, guestCount);

            if (!result.Succeeded || result.Value is null)
            {
                StatusMessage = result.Error ?? "The ticket could not be opened.";
                return;
            }

            OrderId = result.Value.Id;
            StatusMessage = $"Ticket {result.Value.OrderNumber} opened";
            await ReloadAsync();
            AppEvents.NotifyOrdersChanged();
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadOrderAsync(Guid orderId)
    {
        OrderId = orderId;
        await ReloadAsync();
        StatusMessage = "Bill loaded from floor";
    }

    public async Task ReloadAsync()
    {
        if (OrderId is not { } id)
        {
            Lines.Clear();
            OrderNumber = "No open bill";
            OrderSubtitle = "Pick a menu item to start";
            TableLabel = "Counter";
            SubTotal = TaxTotal = DiscountTotal = GrandTotal = PaidTotal = 0m;
            return;
        }

        using var scope = _scopes.CreateScope();
        var order = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().Orders.GetWithDetailsAsync(id);
        if (order is null)
        {
            OrderId = null;
            StatusMessage = "That bill no longer exists.";
            await ReloadAsync();
            return;
        }

        OrderNumber = order.OrderNumber;
        TableLabel = order.TableName ?? order.Type.ToString();
        OrderSubtitle = $"{order.Type} · {order.Status} · {order.Lines.Count(l => !l.IsVoided)} lines · opened {order.OpenedUtc.ToLocalTime():HH:mm}";
        SubTotal = order.SubTotal;
        TaxTotal = order.TaxTotal;
        DiscountTotal = order.DiscountTotal;
        GrandTotal = order.GrandTotal;
        PaidTotal = order.PaidTotal;

        Lines.Clear();
        foreach (var line in order.Lines.Where(l => l.IsDeleted == false))
        {
            Lines.Add(new OrderLineRow
            {
                LineId = line.Id,
                Name = string.IsNullOrEmpty(line.VariantName) ? line.ItemName : $"{line.ItemName} ({line.VariantName})",
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineTotal = line.LineTotal,
                Status = line.IsVoided ? "Void" : line.KitchenStatus.ToString(),
                IsVoided = line.IsVoided
            });
        }
    }

    private async Task AddItemAsync(MenuItemTile? item)
    {
        if (item is null) return;
        if (OrderId is not { } orderId)
        {
            await CreateOrderAsync(OrderType.DineIn);
            if (OrderId is not { } created) return;
            orderId = created;
        }

        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var result = await orders.AddLineAsync(orderId, item.Id);
        StatusMessage = result.Succeeded ? $"{item.Name} added" : result.Error ?? "Item rejected";
        await ReloadAsync();
    }

    private async Task ChangeQuantityAsync(OrderLineRow? row, int delta)
    {
        if (row is null || OrderId is not { } orderId) return;
        var target = Math.Max(0m, row.Quantity + delta);

        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var result = await orders.SetLineQuantityAsync(orderId, row.LineId, target);
        StatusMessage = result.Succeeded ? "Quantity updated" : result.Error ?? "Quantity rejected";
        await ReloadAsync();
    }

    private async Task VoidLineAsync(OrderLineRow? row)
    {
        if (row is null || OrderId is not { } orderId) return;
        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var result = await orders.VoidLineAsync(orderId, row.LineId, $"Voided by {AppSession.EmployeeName}");
        StatusMessage = result.Succeeded ? $"{row.Name} voided" : result.Error ?? "Void rejected";
        await ReloadAsync();
    }

    private async Task SendToKitchenAsync()
    {
        if (OrderId is not { } orderId) return;
        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var result = await orders.SendToKitchenAsync(orderId);
        StatusMessage = result.Succeeded ? "Sent to kitchen display" : result.Error ?? "Kitchen send rejected";
        await ReloadAsync();
    }

    public async Task ApplyDiscountAsync(DiscountType type, decimal value, string reason)
    {
        if (OrderId is not { } orderId) return;
        using var scope = _scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var canApprove = AppSession.Can(Permissions.PosApproveLargeDiscount);
        var result = await orders.ApplyDiscountAsync(orderId, type, value, reason, AppSession.EmployeeName, canApprove);
        StatusMessage = result.Succeeded ? "Discount applied" : result.Error ?? "Discount rejected";
        await ReloadAsync();
    }

    /// <summary>Records a tender and closes the ticket in one guarded step.</summary>
    public async Task<bool> SettleAsync(PaymentMethod method, decimal amount, decimal tendered, string? reference)
    {
        if (OrderId is not { } orderId) return false;

        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var orders = scope.ServiceProvider.GetRequiredService<OrderService>();

            var payment = await orders.AddPaymentAsync(orderId, method, amount, tendered, reference,
                AppSession.EmployeeId, AppSession.EmployeeName);
            if (!payment.Succeeded)
            {
                StatusMessage = payment.Error ?? "Payment rejected";
                return false;
            }

            var complete = await orders.CompleteAsync(orderId);
            if (!complete.Succeeded)
            {
                StatusMessage = complete.Error ?? "The ticket could not be closed.";
                return false;
            }

            await ReloadAsync();
            StatusMessage = $"Ticket settled — change {AppSession.CurrencySymbol} {Math.Max(0m, tendered - amount):N0}";
            AppEvents.NotifyOrdersChanged();
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
