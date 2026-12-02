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

public sealed class IngredientRow
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Sku { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public decimal CurrentStock { get; init; }
    public decimal MinimumStock { get; init; }
    public decimal UnitCost { get; init; }
    public decimal StockValue { get; init; }
    public decimal ReorderQuantity { get; init; }
    public bool IsLowStock => CurrentStock <= MinimumStock;
    public string StatusText => IsLowStock ? "Low" : "Healthy";
    public string StatusColour => IsLowStock ? "#F87171" : "#34D399";
    public string StockText => $"{CurrentStock:0.##} {Unit}";
    public string CoverText => $"{((CurrentStock == 0 ? 0 : CurrentStock / Math.Max(0.01m, MinimumStock)) * 35m):0}% of par";
}

public sealed class ReorderRow
{
    public Guid IngredientId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public decimal SuggestedQuantity { get; init; }
    public decimal UnitCost { get; init; }
    public decimal EstimatedCost { get; init; }
    public string SuggestedText => $"{SuggestedQuantity:0.##} {Unit}";
    public string CostText => $"{AppSession.CurrencySymbol} {EstimatedCost:N0}";
}

/// <summary>Inventory control: par levels, adjustments and purchasing suggestions.</summary>
public sealed class InventoryViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private IngredientRow? _selected;
    private ReorderRow? _selectedReorder;
    private string _summary = "Loading inventory…";
    private string _statusMessage = string.Empty;
    private string _quantity = "1";
    private string _reason = "Goods received";
    private decimal _totalStockValue;
    private bool _isBusy;

    public InventoryViewModel(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        ReceiveCommand = new AsyncRelayCommand(() => AdjustAsync(1), () => Selected is not null);
        IssueCommand = new AsyncRelayCommand(() => AdjustAsync(-1), () => Selected is not null);
        WasteCommand = new AsyncRelayCommand(RecordWasteAsync, () => Selected is not null);
        CreatePurchaseOrderCommand = new AsyncRelayCommand(CreatePurchaseOrderAsync);
        RefreshCommand = new AsyncRelayCommand(LoadAsync);

        AppEvents.OrdersChanged += () => _ = LoadAsync();
        _ = LoadAsync();
    }

    public ObservableCollection<IngredientRow> Items { get; } = new();
    public ObservableCollection<ReorderRow> ReorderSuggestions { get; } = new();

    public ICommand ReceiveCommand { get; }
    public ICommand IssueCommand { get; }
    public ICommand WasteCommand { get; }
    public ICommand CreatePurchaseOrderCommand { get; }
    public ICommand RefreshCommand { get; }

    public IngredientRow? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value)) OnSelectionChanged();
        }
    }

    public ReorderRow? SelectedReorder
    {
        get => _selectedReorder;
        set => SetProperty(ref _selectedReorder, value);
    }

    public string Quantity { get => _quantity; set => SetProperty(ref _quantity, value); }
    public string Reason { get => _reason; set => SetProperty(ref _reason, value); }
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public decimal TotalStockValue { get => _totalStockValue; private set { if (SetProperty(ref _totalStockValue, value)) OnPropertyChanged(nameof(TotalStockValueText)); } }
    public string TotalStockValueText => $"{AppSession.CurrencySymbol} {TotalStockValue:N0}";

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();

            var ingredients = await uow.Repository<Ingredient>().ListAsync(i => i.BranchId == AppSession.BranchId && i.IsActive);
            var selectedId = Selected?.Id;

            Items.Clear();
            foreach (var ingredient in ingredients.OrderBy(i => i.Name))
            {
                Items.Add(new IngredientRow
                {
                    Id = ingredient.Id,
                    Name = ingredient.Name,
                    Sku = ingredient.Sku,
                    Unit = ingredient.Unit,
                    CurrentStock = ingredient.CurrentStock,
                    MinimumStock = ingredient.MinimumStock,
                    UnitCost = ingredient.CostPerUnit,
                    StockValue = ingredient.StockValue,
                    ReorderQuantity = ingredient.ReorderQuantity
                });
            }

            TotalStockValue = Items.Sum(i => i.StockValue);
            var low = Items.Count(i => i.IsLowStock);
            Summary = $"{Items.Count} ingredients · {low} below par";

            Selected = Items.FirstOrDefault(i => i.Id == selectedId) ?? Items.FirstOrDefault(i => i.IsLowStock);

            var suggestions = await inventory.BuildReorderSuggestionsAsync(AppSession.BranchId);
            ReorderSuggestions.Clear();
            foreach (var suggestion in suggestions.OrderByDescending(s => s.EstimatedCost))
            {
                ReorderSuggestions.Add(new ReorderRow
                {
                    IngredientId = suggestion.IngredientId,
                    Name = suggestion.Name,
                    Unit = suggestion.Unit,
                    SuggestedQuantity = suggestion.SuggestedQuantity,
                    UnitCost = suggestion.UnitCost,
                    EstimatedCost = suggestion.EstimatedCost
                });
            }

            StatusMessage = string.Empty;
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

    private void OnSelectionChanged()
    {
        if (Selected is null) return;
        Reason = Selected.IsLowStock ? "Goods received" : Reason;
        OnPropertyChanged(nameof(SelectedStockValueText));
    }

    public string SelectedStockValueText =>
        Selected is null ? "—" : $"{AppSession.CurrencySymbol} {Selected.StockValue:N0}";

    private async Task AdjustAsync(int direction)
    {
        if (Selected is null) return;
        if (!decimal.TryParse(Quantity, out var quantity) || quantity <= 0)
        {
            StatusMessage = "Enter a quantity greater than zero.";
            return;
        }

        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();
            var delta = direction > 0 ? quantity : -quantity;
            var type = direction > 0 ? StockMovementType.Purchase : StockMovementType.Adjustment;

            var result = await inventory.AdjustStockAsync(Selected.Id, delta,
                string.IsNullOrWhiteSpace(Reason) ? "Stock adjustment" : Reason, type, AppSession.EmployeeId);

            StatusMessage = result.Succeeded
                ? $"{Selected.Name} {(direction > 0 ? "received" : "issued")} {quantity:0.##} {Selected.Unit}"
                : result.Error ?? "Adjustment rejected";

            await LoadAsync();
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

    private async Task RecordWasteAsync()
    {
        if (Selected is null) return;
        if (!decimal.TryParse(Quantity, out var quantity) || quantity <= 0)
        {
            StatusMessage = "Enter a quantity greater than zero.";
            return;
        }

        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();
            var result = await inventory.RecordWasteAsync(Selected.Id, quantity,
                string.IsNullOrWhiteSpace(Reason) ? "Spoilage" : Reason, AppSession.EmployeeId);

            StatusMessage = result.Succeeded ? $"Waste of {quantity:0.##} {Selected.Unit} recorded" : result.Error ?? "Waste rejected";
            await LoadAsync();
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

    private async Task CreatePurchaseOrderAsync()
    {
        if (ReorderSuggestions.Count == 0)
        {
            StatusMessage = "Nothing needs reordering right now.";
            return;
        }

        try
        {
            IsBusy = true;
            using var scope = _scopes.CreateScope();
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();

            var supplier = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
                .Repository<Supplier>()
                .FirstOrDefaultAsync(s => s.BranchId == AppSession.BranchId && s.IsActive);

            if (supplier is null)
            {
                StatusMessage = "Register a supplier before raising purchase orders.";
                return;
            }

            var lines = ReorderSuggestions
                .Select(r => (r.IngredientId, r.SuggestedQuantity, r.UnitCost))
                .ToList();

            var result = await inventory.CreatePurchaseOrderAsync(AppSession.BranchId, supplier.Id, lines, AppSession.EmployeeId);
            StatusMessage = result.Succeeded && result.Value is not null
                ? $"Draft purchase order {result.Value.Number} created for review"
                : result.Error ?? "Purchase order rejected";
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
}
