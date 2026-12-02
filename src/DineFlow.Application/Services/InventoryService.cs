using DineFlow.Application.Abstractions;
using DineFlow.Application.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Services;

/// <summary>
/// Inventory operations: receiving purchase orders, manual adjustments, waste recording and the
/// low-stock work list consumed by both the desktop UI and the AI copilot.
/// </summary>
public sealed class InventoryService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public InventoryService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public Task<List<Ingredient>> GetLowStockAsync(Guid branchId, CancellationToken ct = default) =>
        _uow.Inventory.GetLowStockAsync(branchId, ct);

    /// <summary>Signed adjustment: positive adds stock, negative removes it.</summary>
    public async Task<Result<Ingredient>> AdjustStockAsync(
        Guid ingredientId,
        decimal delta,
        string reason,
        StockMovementType type = StockMovementType.Adjustment,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var ingredient = await _uow.Repository<Ingredient>().FindAsync(ingredientId, ct);
        if (ingredient is null) return Result<Ingredient>.Fail("Ingredient not found.", "INGREDIENT_NOT_FOUND");
        if (delta == 0m) return Result<Ingredient>.Fail("Adjustment must be non-zero.", "INVALID_QUANTITY");

        var newBalance = ingredient.CurrentStock + delta;
        if (newBalance < 0m)
            return Result<Ingredient>.Fail($"Adjustment would drive {ingredient.Name} below zero.", "NEGATIVE_STOCK");

        ingredient.CurrentStock = Money.Round(newBalance);
        _uow.Repository<Ingredient>().Update(ingredient);

        await _uow.Repository<StockMovement>().AddAsync(new StockMovement
        {
            BranchId = ingredient.BranchId,
            IngredientId = ingredient.Id,
            IngredientName = ingredient.Name,
            Type = type,
            Quantity = Money.Round(delta),
            UnitCost = ingredient.CostPerUnit,
            BalanceAfter = ingredient.CurrentStock,
            Reason = reason,
            EmployeeId = employeeId,
            OccurredUtc = _clock.UtcNow
        }, ct);

        await _uow.SaveChangesAsync(ct);
        return Result<Ingredient>.Ok(ingredient);
    }

    public async Task<Result<PurchaseOrder>> CreatePurchaseOrderAsync(
        Guid branchId,
        Guid supplierId,
        IEnumerable<(Guid IngredientId, decimal Quantity, decimal UnitCost)> lines,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var supplier = await _uow.Repository<Supplier>().FindAsync(supplierId, ct);
        if (supplier is null) return Result<PurchaseOrder>.Fail("Supplier not found.", "SUPPLIER_NOT_FOUND");

        var purchaseOrder = new PurchaseOrder
        {
            BranchId = branchId,
            SupplierId = supplierId,
            Supplier = supplier,
            Status = PurchaseOrderStatus.Ordered,
            OrderedUtc = _clock.UtcNow,
            CreatedByEmployeeId = employeeId,
            Number = $"PO-{_clock.UtcNow:yyyyMMdd}-{Random.Shared.Next(100, 999)}"
        };

        foreach (var (ingredientId, quantity, unitCost) in lines)
        {
            if (quantity <= 0m) continue;
            var ingredient = await _uow.Repository<Ingredient>().FindAsync(ingredientId, ct);
            if (ingredient is null) continue;

            purchaseOrder.Lines.Add(new PurchaseOrderLine
            {
                PurchaseOrderId = purchaseOrder.Id,
                IngredientId = ingredient.Id,
                IngredientName = ingredient.Name,
                Quantity = quantity,
                UnitCost = Money.Round(unitCost)
            });
        }

        if (purchaseOrder.Lines.Count == 0)
            return Result<PurchaseOrder>.Fail("Purchase order needs at least one line.", "EMPTY_PURCHASE_ORDER");

        await _uow.Repository<PurchaseOrder>().AddAsync(purchaseOrder, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<PurchaseOrder>.Ok(purchaseOrder);
    }

    /// <summary>
    /// Receives a purchase order: increases stock using a weighted average cost, writes an audit
    /// movement per line and marks the order as received.
    /// </summary>
    public async Task<Result<PurchaseOrder>> ReceivePurchaseOrderAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        return await _uow.ExecuteInTransactionAsync(async token =>
        {
            var purchaseOrder = await _uow.Repository<PurchaseOrder>().FindAsync(purchaseOrderId, token);
            if (purchaseOrder is null) return Result<PurchaseOrder>.Fail("Purchase order not found.", "PO_NOT_FOUND");
            if (purchaseOrder.Status == PurchaseOrderStatus.Received)
                return Result<PurchaseOrder>.Fail("Purchase order was already received.", "ALREADY_RECEIVED");

            var lines = _uow.Repository<PurchaseOrderLine>().Query()
                .Where(l => l.PurchaseOrderId == purchaseOrderId).ToList();

            foreach (var line in lines)
            {
                var ingredient = await _uow.Repository<Ingredient>().FindAsync(line.IngredientId, token);
                if (ingredient is null) continue;

                var previousValue = ingredient.CurrentStock * ingredient.CostPerUnit;
                var receivedValue = line.Quantity * line.UnitCost;
                var newQuantity = ingredient.CurrentStock + line.Quantity;

                ingredient.CurrentStock = Money.Round(newQuantity);
                ingredient.CostPerUnit = newQuantity <= 0m
                    ? line.UnitCost
                    : Money.Round((previousValue + receivedValue) / newQuantity);
                _uow.Repository<Ingredient>().Update(ingredient);

                line.ReceivedQuantity = line.Quantity;
                _uow.Repository<PurchaseOrderLine>().Update(line);

                await _uow.Repository<StockMovement>().AddAsync(new StockMovement
                {
                    BranchId = purchaseOrder.BranchId,
                    IngredientId = ingredient.Id,
                    IngredientName = ingredient.Name,
                    Type = StockMovementType.Purchase,
                    Quantity = line.Quantity,
                    UnitCost = line.UnitCost,
                    BalanceAfter = ingredient.CurrentStock,
                    Reference = purchaseOrder.Number,
                    ReferenceId = purchaseOrder.Id,
                    OccurredUtc = _clock.UtcNow
                }, token);
            }

            purchaseOrder.Status = PurchaseOrderStatus.Received;
            purchaseOrder.ReceivedUtc = _clock.UtcNow;
            _uow.Repository<PurchaseOrder>().Update(purchaseOrder);

            await _uow.SaveChangesAsync(token);
            return Result<PurchaseOrder>.Ok(purchaseOrder);
        }, ct);
    }

    /// <summary>Builds a suggested order for everything at or below its minimum level.</summary>
    public async Task<List<ReorderSuggestion>> BuildReorderSuggestionsAsync(Guid branchId, CancellationToken ct = default)
    {
        var low = await _uow.Inventory.GetLowStockAsync(branchId, ct);

        return low.Select(i =>
        {
            var quantity = i.ReorderQuantity > 0m
                ? i.ReorderQuantity
                : Math.Max(i.MinimumStock * 2m - i.CurrentStock, i.MinimumStock);
            return new ReorderSuggestion(
                i.Id,
                i.Name,
                i.Unit,
                i.CurrentStock,
                i.MinimumStock,
                Money.Round(quantity),
                Money.Round(quantity * i.CostPerUnit),
                i.CostPerUnit);
        })
        .OrderByDescending(s => s.EstimatedCost)
        .ToList();
    }

    public async Task<Result> RecordWasteAsync(Guid ingredientId, decimal quantity, string reason, Guid? employeeId = null, CancellationToken ct = default)
    {
        if (quantity <= 0m) return Result.Fail("Waste quantity must be positive.", "INVALID_QUANTITY");
        var result = await AdjustStockAsync(ingredientId, -quantity, reason, StockMovementType.Waste, employeeId, ct);
        return result.Succeeded ? Result.Ok() : Result.Fail(result.Error ?? "Waste could not be recorded.", result.ErrorCode);
    }
}

public sealed record ReorderSuggestion(
    Guid IngredientId,
    string Name,
    string Unit,
    decimal CurrentStock,
    decimal MinimumStock,
    decimal SuggestedQuantity,
    decimal EstimatedCost,
    decimal UnitCost);
