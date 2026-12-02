using DineFlow.Application.Abstractions;
using DineFlow.Application.Common;
using DineFlow.Application.Pricing;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Services;

/// <summary>
/// Owns the point-of-sale ticket lifecycle: create → add lines → discount → send to kitchen →
/// take payments → complete (with stock deduction) or void.
/// Every money mutation goes through <see cref="PricingCalculator"/> so totals are reproducible.
/// </summary>
public sealed class OrderService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public OrderService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    // ---------------------------------------------------------------- creation

    public async Task<Result<Order>> CreateOrderAsync(
        Guid branchId,
        OrderType type,
        Guid? tableId,
        Guid employeeId,
        string employeeName,
        int guestCount = 1,
        string? customerName = null,
        Guid? customerId = null,
        CancellationToken ct = default)
    {
        var branch = await _uow.Repository<Branch>().FindAsync(branchId, ct);
        if (branch is null) return Result<Order>.Fail("Branch not found.", "BRANCH_NOT_FOUND");

        if (tableId is { } id)
        {
            var table = await _uow.Repository<RestaurantTable>().FindAsync(id, ct);
            if (table is null) return Result<Order>.Fail("Table not found.", "TABLE_NOT_FOUND");
            if (table.Status == TableStatus.Occupied && table.CurrentOrderId is not null)
                return Result<Order>.Fail($"Table {table.Name} already has an open ticket.", "TABLE_OCCUPIED");
        }

        var today = _clock.Today;
        var sequence = await _uow.Orders.NextDailySequenceAsync(branchId, today, ct);

        var order = new Order
        {
            BranchId = branchId,
            OrderNumber = $"{today:yyyyMMdd}-{sequence:D4}",
            DailySequence = sequence,
            Type = type,
            Status = OrderStatus.Open,
            TableId = tableId,
            EmployeeId = employeeId,
            EmployeeName = employeeName,
            GuestCount = Math.Max(1, guestCount),
            CustomerId = customerId,
            CustomerName = customerName,
            OpenedUtc = _clock.UtcNow
        };

        if (tableId is { } tableKey)
        {
            var table = await _uow.Repository<RestaurantTable>().FindAsync(tableKey, ct);
            if (table is not null)
            {
                table.Status = TableStatus.Occupied;
                table.CurrentOrderId = order.Id;
                table.AssignedEmployeeId = employeeId;
                order.TableName = table.Name;
                _uow.Repository<RestaurantTable>().Update(table);
            }
        }

        PricingCalculator.Recalculate(order, branch.ServiceChargePercent);
        await _uow.Orders.AddAsync(order, ct);
        await _uow.SaveChangesAsync(ct);

        return Result<Order>.Ok(order);
    }

    // ---------------------------------------------------------------- lines

    public async Task<Result<Order>> AddLineAsync(
        Guid orderId,
        Guid menuItemId,
        decimal quantity = 1m,
        string? variantName = null,
        IReadOnlyList<(string Name, decimal PriceDelta)>? modifiers = null,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (quantity <= 0m) return Result<Order>.Fail("Quantity must be greater than zero.", "INVALID_QUANTITY");

        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (order.Status is OrderStatus.Completed or OrderStatus.Voided or OrderStatus.Refunded)
            return Result<Order>.Fail("This ticket is already closed.", "ORDER_CLOSED");

        var item = await _uow.Menu.GetItemWithOptionsAsync(menuItemId, ct);
        if (item is null) return Result<Order>.Fail("Menu item not found.", "ITEM_NOT_FOUND");
        if (!item.IsActive || !item.IsAvailable)
            return Result<Order>.Fail($"{item.Name} is currently unavailable.", "ITEM_UNAVAILABLE");

        var unitPrice = item.Price;
        if (!string.IsNullOrWhiteSpace(variantName))
        {
            var variant = item.Variants.FirstOrDefault(v => string.Equals(v.Name, variantName, StringComparison.OrdinalIgnoreCase));
            if (variant is null) return Result<Order>.Fail("Selected size is not available.", "VARIANT_NOT_FOUND");
            unitPrice += variant.PriceDelta;
        }

        // Merge with an identical existing line to keep tickets readable.
        var existing = order.Lines.FirstOrDefault(l =>
            !l.IsVoided &&
            l.MenuItemId == menuItemId &&
            string.Equals(l.VariantName, variantName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(l.Notes, notes, StringComparison.OrdinalIgnoreCase) &&
            l.Modifiers.Count == (modifiers?.Count ?? 0));

        if (existing is not null)
        {
            existing.Quantity += quantity;
        }
        else
        {
            var line = new OrderLine
            {
                OrderId = order.Id,
                MenuItemId = item.Id,
                ItemName = item.Name,
                VariantName = variantName,
                CategoryName = item.Category?.Name,
                UnitPrice = Money.Round(unitPrice),
                Quantity = quantity,
                TaxRatePercent = item.TaxRatePercent,
                IsTaxInclusive = item.IsTaxInclusive,
                Notes = notes,
                KitchenSection = item.KitchenSection,
                PrepMinutes = item.PrepMinutes
            };

            foreach (var modifier in modifiers ?? Array.Empty<(string, decimal)>())
            {
                line.Modifiers.Add(new OrderLineModifier
                {
                    OrderLineId = line.Id,
                    Name = modifier.Name,
                    PriceDelta = modifier.PriceDelta
                });
            }

            order.Lines.Add(line);

            // Graph-attached children that already carry a client-generated Guid key are
            // inferred as "Modified", which turns the first save into an UPDATE of a row
            // that does not exist yet. Register explicitly so EF issues an INSERT.
            await _uow.Repository<OrderLine>().AddAsync(line, ct);
            foreach (var modifier in line.Modifiers)
                await _uow.Repository<OrderLineModifier>().AddAsync(modifier, ct);
        }

        await RepriceAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    public async Task<Result<Order>> SetLineQuantityAsync(Guid orderId, Guid lineId, decimal quantity, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");

        var line = order.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null) return Result<Order>.Fail("Line not found.", "LINE_NOT_FOUND");

        if (quantity <= 0m)
        {
            order.Lines.Remove(line);
            _uow.Repository<OrderLine>().Remove(line);
        }
        else
        {
            line.Quantity = quantity;
        }

        await RepriceAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    /// <summary>
    /// Voids a single line. If the line was already fired to the kitchen the kitchen display is
    /// notified through the <see cref="OrderLine.KitchenStatus"/> flag being reset.
    /// </summary>
    public async Task<Result<Order>> VoidLineAsync(Guid orderId, Guid lineId, string reason, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");

        var line = order.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null) return Result<Order>.Fail("Line not found.", "LINE_NOT_FOUND");

        line.IsVoided = true;
        line.VoidReason = reason;
        line.KitchenStatus = KitchenItemStatus.NotSent;

        await RepriceAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    // ---------------------------------------------------------------- discount

    public async Task<Result<Order>> ApplyDiscountAsync(
        Guid orderId,
        DiscountType type,
        decimal value,
        string reason,
        string? approvedBy = null,
        bool hasApprovalPermission = false,
        CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (order.Status is OrderStatus.Completed or OrderStatus.Voided)
            return Result<Order>.Fail("Discounts cannot be applied to a closed ticket.", "ORDER_CLOSED");

        var lineDiscounts = order.Lines.Where(l => !l.IsVoided).Sum(l => l.DiscountAmount);
        var amount = PricingCalculator.ComputeOrderDiscount(order.Lines, type, value);

        var effectivePercent = order.SubTotal <= 0m ? 0m : amount / order.SubTotal * 100m;
        if (effectivePercent > Permissions_LargeDiscountThreshold && !hasApprovalPermission)
            return Result<Order>.Fail(
                $"A discount above {Permissions_LargeDiscountThreshold:0}% requires manager approval.",
                "DISCOUNT_APPROVAL_REQUIRED");

        order.DiscountTotal = Money.Round(lineDiscounts + amount);
        order.DiscountReason = reason;
        order.DiscountApprovedBy = approvedBy;

        await RepriceAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    private const decimal Permissions_LargeDiscountThreshold = 15m;

    // ---------------------------------------------------------------- kitchen

    public async Task<Result<Order>> SendToKitchenAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (!order.Lines.Any(l => !l.IsVoided))
            return Result<Order>.Fail("Add at least one item before sending the ticket.", "EMPTY_ORDER");

        var now = _clock.UtcNow;
        foreach (var line in order.Lines.Where(l => !l.IsVoided && l.KitchenStatus == KitchenItemStatus.NotSent))
        {
            line.KitchenStatus = KitchenItemStatus.Queued;
            line.QueuedUtc = now;
        }

        order.Status = OrderStatus.SentToKitchen;
        order.SentToKitchenUtc ??= now;

        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    public async Task<Result> UpdateKitchenStatusAsync(Guid lineId, KitchenItemStatus status, CancellationToken ct = default)
    {
        var line = await _uow.Repository<OrderLine>().FindAsync(lineId, ct);
        if (line is null) return Result.Fail("Line not found.", "LINE_NOT_FOUND");

        line.KitchenStatus = status;
        var now = _clock.UtcNow;
        switch (status)
        {
            case KitchenItemStatus.Preparing:
                line.StartedUtc ??= now;
                break;
            case KitchenItemStatus.Ready:
                line.ReadyUtc ??= now;
                break;
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Ok();
    }

    // ---------------------------------------------------------------- payments

    public async Task<Result<Payment>> AddPaymentAsync(
        Guid orderId,
        PaymentMethod method,
        decimal amount,
        decimal tendered = 0m,
        string? reference = null,
        Guid? employeeId = null,
        string? employeeName = null,
        CancellationToken ct = default)
    {
        if (amount <= 0m) return Result<Payment>.Fail("Payment amount must be positive.", "INVALID_AMOUNT");

        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Payment>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (order.Status is OrderStatus.Voided) return Result<Payment>.Fail("Ticket was voided.", "ORDER_VOIDED");

        var payment = new Payment
        {
            OrderId = order.Id,
            Method = method,
            Amount = Money.Round(amount),
            Tendered = Money.Round(tendered > 0m ? tendered : amount),
            Change = Money.Round(Math.Max(0m, (tendered > 0m ? tendered : amount) - amount)),
            Reference = reference,
            Status = PaymentStatus.Completed,
            EmployeeId = employeeId ?? order.EmployeeId,
            EmployeeName = employeeName ?? order.EmployeeName,
            PaidUtc = _clock.UtcNow
        };

        order.Payments.Add(payment);
        order.RecalculatePaidTotal();
        order.ChangeGiven = Money.Round(order.Payments.Where(p => p.Method == PaymentMethod.Cash)
                                                        .Sum(p => p.Change));

        await _uow.Repository<Payment>().AddAsync(payment, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Payment>.Ok(payment);
    }

    /// <summary>
    /// Closes a paid ticket: deducts recipe-based stock, awards loyalty points, frees the table
    /// and raises low-stock alerts. Runs in a single transaction.
    /// </summary>
    public async Task<Result<Order>> CompleteAsync(Guid orderId, int loyaltyPointsPer100 = 5, CancellationToken ct = default)
    {
        return await _uow.ExecuteInTransactionAsync(async token =>
        {
            var order = await _uow.Orders.GetWithDetailsAsync(orderId, token);
            if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
            if (order.Status is OrderStatus.Completed) return Result<Order>.Fail("Ticket already completed.", "ALREADY_COMPLETED");
            if (order.Status is OrderStatus.Voided) return Result<Order>.Fail("Ticket was voided.", "ORDER_VOIDED");
            if (!order.Lines.Any(l => !l.IsVoided)) return Result<Order>.Fail("Ticket has no items.", "EMPTY_ORDER");

            order.RecalculatePaidTotal();
            if (!order.IsFullyPaid)
                return Result<Order>.Fail($"Outstanding balance of {order.BalanceDue:0.00}.", "BALANCE_DUE");

            order.Status = OrderStatus.Completed;
            order.ClosedUtc = _clock.UtcNow;

            await DeductStockAsync(order, token);

            if (order.CustomerId is { } customerId)
            {
                var customer = await _uow.Repository<Customer>().FindAsync(customerId, token);
                if (customer is not null)
                {
                    var awarded = (int)Math.Floor(order.GrandTotal / 100m * loyaltyPointsPer100);
                    customer.LoyaltyPoints += awarded;
                    customer.LifetimeSpend = Money.Round(customer.LifetimeSpend + order.GrandTotal);
                    customer.VisitCount += 1;
                    customer.LastVisitUtc = _clock.UtcNow;
                    customer.Tier = AwardTier(customer.LifetimeSpend);

                    _uow.Repository<Customer>().Update(customer);

                    await _uow.Repository<LoyaltyTransaction>().AddAsync(new LoyaltyTransaction
                    {
                        BranchId = order.BranchId,
                        CustomerId = customer.Id,
                        Points = awarded,
                        Reason = $"Order {order.OrderNumber}",
                        OrderId = order.Id,
                        OccurredUtc = _clock.UtcNow
                    }, token);
                }
            }

            if (order.TableId is { } tableId)
            {
                var table = await _uow.Repository<RestaurantTable>().FindAsync(tableId, token);
                if (table is not null)
                {
                    table.Status = TableStatus.Cleaning;
                    table.CurrentOrderId = null;
                    _uow.Repository<RestaurantTable>().Update(table);
                }
            }

            await _uow.SaveChangesAsync(token);
            return Result<Order>.Ok(order);
        }, ct);
    }

    private static LoyaltyTier AwardTier(decimal lifetimeSpend) => lifetimeSpend switch
    {
        >= 200_000m => LoyaltyTier.Platinum,
        >= 75_000m => LoyaltyTier.Gold,
        >= 20_000m => LoyaltyTier.Silver,
        _ => LoyaltyTier.Bronze
    };

    private async Task DeductStockAsync(Order order, CancellationToken ct)
    {
        var alerts = new List<SystemAlert>();

        foreach (var line in order.Lines.Where(l => !l.IsVoided))
        {
            var recipe = await _uow.Inventory.GetRecipeAsync(line.MenuItemId, ct);
            foreach (var component in recipe)
            {
                var ingredient = await _uow.Repository<Ingredient>().FindAsync(component.IngredientId, ct);
                if (ingredient is null) continue;

                var wasteFactor = 1m + component.WastagePercent / 100m;
                var consumed = Money.Round(line.Quantity * component.Quantity * wasteFactor);
                if (consumed <= 0m) continue;

                ingredient.CurrentStock = Money.Round(ingredient.CurrentStock - consumed);
                _uow.Repository<Ingredient>().Update(ingredient);

                await _uow.Repository<StockMovement>().AddAsync(new StockMovement
                {
                    BranchId = order.BranchId,
                    IngredientId = ingredient.Id,
                    IngredientName = ingredient.Name,
                    Type = StockMovementType.Consumption,
                    Quantity = -consumed,
                    UnitCost = ingredient.CostPerUnit,
                    BalanceAfter = ingredient.CurrentStock,
                    Reference = order.OrderNumber,
                    ReferenceId = order.Id,
                    OccurredUtc = _clock.UtcNow
                }, ct);

                if (ingredient.IsLowStock)
                {
                    alerts.Add(new SystemAlert
                    {
                        BranchId = order.BranchId,
                        Category = "Inventory",
                        Severity = ingredient.CurrentStock <= 0m ? AlertSeverity.Critical : AlertSeverity.Warning,
                        Title = $"Low stock: {ingredient.Name}",
                        Message = $"{ingredient.Name} is at {ingredient.CurrentStock:0.##} {ingredient.Unit} (minimum {ingredient.MinimumStock:0.##}).",
                        Reference = ingredient.Id.ToString()
                    });
                }
            }
        }

        if (alerts.Count > 0) await _uow.Repository<SystemAlert>().AddRangeAsync(alerts, ct);
    }

    // ---------------------------------------------------------------- void / refund

    public async Task<Result<Order>> VoidOrderAsync(Guid orderId, string reason, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (order.Status == OrderStatus.Completed)
            return Result<Order>.Fail("Completed tickets require a refund, not a void.", "USE_REFUND");

        order.Status = OrderStatus.Voided;
        order.Notes = string.IsNullOrWhiteSpace(order.Notes) ? $"VOID: {reason}" : $"{order.Notes} | VOID: {reason}";
        order.ClosedUtc = _clock.UtcNow;

        if (order.TableId is { } tableId)
        {
            var table = await _uow.Repository<RestaurantTable>().FindAsync(tableId, ct);
            if (table is not null && table.CurrentOrderId == order.Id)
            {
                table.Status = TableStatus.Available;
                table.CurrentOrderId = null;
                _uow.Repository<RestaurantTable>().Update(table);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    public async Task<Result<Order>> RefundAsync(Guid orderId, string reason, decimal? amount = null, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<Order>.Fail("Order not found.", "ORDER_NOT_FOUND");
        if (order.Status != OrderStatus.Completed)
            return Result<Order>.Fail("Only completed tickets can be refunded.", "NOT_COMPLETED");

        var refundAmount = Money.Round(amount ?? order.GrandTotal);
        if (refundAmount <= 0m || refundAmount > order.PaidTotal)
            return Result<Order>.Fail("Refund amount exceeds the amount paid.", "INVALID_REFUND_AMOUNT");

        await _uow.Repository<Payment>().AddAsync(new Payment
        {
            OrderId = order.Id,
            Method = order.Payments.FirstOrDefault()?.Method ?? PaymentMethod.Cash,
            Amount = -refundAmount,
            Tendered = 0m,
            Status = PaymentStatus.Refunded,
            Reference = $"REFUND: {reason}",
            EmployeeId = order.EmployeeId,
            EmployeeName = order.EmployeeName,
            PaidUtc = _clock.UtcNow
        }, ct);

        order.Status = refundAmount >= order.PaidTotal ? OrderStatus.Refunded : order.Status;
        order.PaidTotal = Money.Round(order.PaidTotal - refundAmount);

        await _uow.SaveChangesAsync(ct);
        return Result<Order>.Ok(order);
    }

    // ---------------------------------------------------------------- table moves

    public async Task<Result> MoveToTableAsync(Guid orderId, Guid targetTableId, CancellationToken ct = default)
    {
        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result.Fail("Order not found.", "ORDER_NOT_FOUND");

        var target = await _uow.Repository<RestaurantTable>().FindAsync(targetTableId, ct);
        if (target is null) return Result.Fail("Table not found.", "TABLE_NOT_FOUND");
        if (target.Status == TableStatus.Occupied) return Result.Fail("Target table is occupied.", "TABLE_OCCUPIED");

        if (order.TableId is { } previousId)
        {
            var previous = await _uow.Repository<RestaurantTable>().FindAsync(previousId, ct);
            if (previous is not null)
            {
                previous.Status = TableStatus.Available;
                previous.CurrentOrderId = null;
                _uow.Repository<RestaurantTable>().Update(previous);
            }
        }

        target.Status = TableStatus.Occupied;
        target.CurrentOrderId = order.Id;
        order.TableId = target.Id;
        order.TableName = target.Name;
        _uow.Repository<RestaurantTable>().Update(target);

        await _uow.SaveChangesAsync(ct);
        return Result.Ok();
    }

    // ---------------------------------------------------------------- helpers

    public async Task<Result<IReadOnlyList<decimal>>> SplitEvenlyAsync(Guid orderId, int ways, CancellationToken ct = default)
    {
        if (ways is < 2 or > 20) return Result<IReadOnlyList<decimal>>.Fail("Split between 2 and 20 guests.", "INVALID_SPLIT");

        var order = await _uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<IReadOnlyList<decimal>>.Fail("Order not found.", "ORDER_NOT_FOUND");

        return Result<IReadOnlyList<decimal>>.Ok(PricingCalculator.SplitEvenly(order.GrandTotal, ways));
    }

    /// <summary>Reprices the ticket using the branch service charge configuration.</summary>
    public async Task RepriceAsync(Order order, CancellationToken ct = default)
    {
        var branch = await _uow.Repository<Branch>().FindAsync(order.BranchId, ct);
        PricingCalculator.Recalculate(order, branch?.ServiceChargePercent ?? 0m);
    }
}
