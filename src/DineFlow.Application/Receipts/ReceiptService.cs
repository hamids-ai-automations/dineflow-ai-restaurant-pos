using DineFlow.Application.Abstractions;
using DineFlow.Application.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Receipts;

/// <summary>
/// Builds printable receipts from a closed or open ticket. The service is read-only: it never
/// mutates the order, so a reprint of an old receipt always shows the historical prices that were
/// stored on the ticket lines.
/// </summary>
public sealed class ReceiptService(IUnitOfWork uow)
{
    private const string FooterKey = "receipt.footer";
    private const string HeaderKey = "receipt.header";
    private const string DefaultFooter = "Thank you for dining with us";

    /// <summary>Loads the ticket and produces a receipt document.</summary>
    public async Task<Result<ReceiptDocument>> BuildAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetWithDetailsAsync(orderId, ct);
        if (order is null) return Result<ReceiptDocument>.Fail("Order not found.", "ORDER_NOT_FOUND");

        var branch = await uow.Repository<Branch>().FindAsync(order.BranchId, ct);
        if (branch is null) return Result<ReceiptDocument>.Fail("Branch not found.", "BRANCH_NOT_FOUND");

        var settings = await uow.Repository<BranchSetting>().ListAsync(s => s.BranchId == order.BranchId, ct);
        var footer = settings.FirstOrDefault(s => s.Key == FooterKey)?.Value;
        var header = settings.FirstOrDefault(s => s.Key == HeaderKey)?.Value;

        var lines = order.Lines
            .OrderBy(l => l.CreatedUtc)
            .Select(l => new ReceiptLine(
                l.ItemName,
                l.VariantName,
                l.Quantity,
                l.UnitPrice,
                l.LineTotal,
                l.Notes,
                l.Modifiers.Select(m => m.PriceDelta == 0m ? m.Name : $"{m.Name} ({m.PriceDelta:+0.##;-0.##})").ToList(),
                l.IsVoided))
            .ToList();

        var taxes = order.Lines
            .Where(l => !l.IsVoided && l.TaxRatePercent > 0m)
            .GroupBy(l => l.TaxRatePercent)
            .Select(g => new ReceiptTaxLine(
                "GST",
                g.Key,
                g.Sum(l => l.LineTotal - l.TaxAmount),
                g.Sum(l => l.TaxAmount)))
            .OrderBy(t => t.RatePercent)
            .ToList();

        var payments = order.Payments
            .Where(p => p.Status != PaymentStatus.Failed)
            .OrderBy(p => p.PaidUtc)
            .Select(p => new ReceiptPaymentLine(
                p.Method.ToString(),
                p.Amount,
                p.Tendered,
                p.Change,
                p.Reference))
            .ToList();

        var document = new ReceiptDocument(
            RestaurantName: string.IsNullOrWhiteSpace(header) ? branch.Name : header!,
            BranchName: branch.Name,
            Address: branch.Address,
            Phone: branch.Phone,
            CurrencySymbol: branch.CurrencySymbol,
            OrderNumber: order.OrderNumber,
            OrderType: order.Type.ToString(),
            TableName: order.TableName,
            CashierName: order.EmployeeName,
            OpenedLocal: order.OpenedUtc.ToLocalTime(),
            GuestCount: order.GuestCount,
            Lines: lines,
            Taxes: taxes,
            Payments: payments,
            SubTotal: order.SubTotal,
            DiscountTotal: order.DiscountTotal,
            ServiceCharge: order.ServiceCharge,
            TaxTotal: order.TaxTotal,
            Rounding: order.RoundingAdjustment,
            GrandTotal: order.GrandTotal,
            PaidTotal: order.PaidTotal,
            ChangeGiven: order.ChangeGiven,
            Footer: string.IsNullOrWhiteSpace(footer) ? DefaultFooter : footer!);

        return Result<ReceiptDocument>.Ok(document);
    }
}
