using DineFlow.Domain.Entities;

namespace DineFlow.Api.Contracts;

public sealed record LoginRequest(string Username, string Password, Guid? BranchId = null);

public sealed record LoginResponse(
    string Token,
    DateTime ExpiresUtc,
    Guid EmployeeId,
    string FullName,
    string Username,
    string Role,
    Guid BranchId,
    IReadOnlyList<string> Permissions);

public sealed record CreateOrderRequest(
    string Type,
    Guid? TableId = null,
    int GuestCount = 1,
    string? CustomerName = null);

public sealed record ModifierRequest(string Name, decimal PriceDelta = 0m);

public sealed record AddLineRequest(
    Guid MenuItemId,
    decimal Quantity = 1m,
    string? VariantName = null,
    IReadOnlyList<ModifierRequest>? Modifiers = null,
    string? Notes = null);

public sealed record SetQuantityRequest(decimal Quantity);

public sealed record ApplyDiscountRequest(string Type, decimal Value, string Reason);

public sealed record PaymentRequest(
    string Method,
    decimal Amount,
    decimal Tendered = 0m,
    string? Reference = null);

public sealed record KitchenStatusRequest(string Status);

public sealed record AdjustStockRequest(decimal Delta, string Reason, string Type = "Adjustment");

public sealed record CopilotAskRequest(string Question);

public static class OrderMapping
{
    public static object ToDetail(this Order order) => new
    {
        order.Id,
        order.OrderNumber,
        type = order.Type.ToString(),
        status = order.Status.ToString(),
        order.TableId,
        order.TableName,
        order.CustomerName,
        order.GuestCount,
        order.SubTotal,
        order.DiscountTotal,
        order.DiscountReason,
        order.TaxTotal,
        order.ServiceCharge,
        order.RoundingAdjustment,
        order.GrandTotal,
        order.PaidTotal,
        order.ChangeGiven,
        order.Notes,
        order.OpenedUtc,
        order.SentToKitchenUtc,
        order.ClosedUtc,
        lines = order.Lines.Select(line => new
        {
            line.Id,
            line.ItemName,
            line.VariantName,
            line.Quantity,
            line.UnitPrice,
            line.DiscountAmount,
            line.TaxAmount,
            line.LineTotal,
            line.Notes,
            line.KitchenSection,
            kitchenStatus = line.KitchenStatus.ToString(),
            line.IsVoided,
            line.VoidReason,
            line.QueuedUtc
        })
    };
}
