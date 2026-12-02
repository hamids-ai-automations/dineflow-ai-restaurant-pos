using System.Globalization;
using System.Text;

namespace DineFlow.Application.Receipts;

/// <summary>One printed ticket line.</summary>
public sealed record ReceiptLine(
    string Name,
    string? Variant,
    decimal Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    string? Notes,
    IReadOnlyList<string> Modifiers,
    bool IsVoided);

/// <summary>Tax grouped by rate, as printed on a GST compliant receipt.</summary>
public sealed record ReceiptTaxLine(string Name, decimal RatePercent, decimal TaxableAmount, decimal TaxAmount);

/// <summary>One captured payment on the ticket.</summary>
public sealed record ReceiptPaymentLine(
    string Method,
    decimal Amount,
    decimal Tendered,
    decimal Change,
    string? Reference);

/// <summary>
/// Immutable snapshot of everything a receipt needs. Rendering is pure, so the same document can be
/// written to a thermal printer, saved as text, or re-printed months later without touching the DB.
/// </summary>
public sealed record ReceiptDocument(
    string RestaurantName,
    string BranchName,
    string? Address,
    string? Phone,
    string CurrencySymbol,
    string OrderNumber,
    string OrderType,
    string? TableName,
    string? CashierName,
    DateTime OpenedLocal,
    int GuestCount,
    IReadOnlyList<ReceiptLine> Lines,
    IReadOnlyList<ReceiptTaxLine> Taxes,
    IReadOnlyList<ReceiptPaymentLine> Payments,
    decimal SubTotal,
    decimal DiscountTotal,
    decimal ServiceCharge,
    decimal TaxTotal,
    decimal Rounding,
    decimal GrandTotal,
    decimal PaidTotal,
    decimal ChangeGiven,
    string Footer)
{
    public decimal BalanceDue => Math.Round(GrandTotal - PaidTotal, 2, MidpointRounding.AwayFromZero);

    /// <summary>Renders a plain text receipt (default 42 columns, the standard 80mm thermal width).</summary>
    public string ToPlainText(int width = 42)
    {
        var sb = new StringBuilder();
        var money = FormatMoney;

        void Centered(string text)
        {
            text = text.Length >= width ? text[..width] : text;
            var pad = Math.Max(0, (width - text.Length) / 2);
            sb.AppendLine(new string(' ', pad) + text);
        }

        void Rule(char c = '-') => sb.AppendLine(new string(c, width));

        void Pair(string left, string right)
        {
            var room = width - right.Length - 1;
            if (left.Length > room) left = room > 1 ? left[..(room - 1)] + "…" : left;
            sb.AppendLine(left.PadRight(Math.Max(1, room)) + " " + right);
        }

        Centered(RestaurantName.ToUpperInvariant());
        Centered(BranchName);
        if (!string.IsNullOrWhiteSpace(Address)) Centered(Address!);
        if (!string.IsNullOrWhiteSpace(Phone)) Centered($"Tel: {Phone}");
        Rule('=');

        Pair("Receipt #", OrderNumber);
        Pair("Date", OpenedLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Pair("Type", OrderType);
        if (!string.IsNullOrWhiteSpace(TableName)) Pair("Table", TableName!);
        if (!string.IsNullOrWhiteSpace(CashierName)) Pair("Served by", CashierName!);
        Pair("Guests", GuestCount.ToString(CultureInfo.InvariantCulture));

        Rule();
        foreach (var line in Lines)
        {
            var name = string.IsNullOrWhiteSpace(line.Variant) ? line.Name : $"{line.Name} ({line.Variant})";
            Pair($"{line.Quantity:0.##} x {name}", money(line.IsVoided ? 0m : line.LineTotal));
            foreach (var modifier in line.Modifiers) sb.AppendLine($"  + {modifier}");
            if (!string.IsNullOrWhiteSpace(line.Notes)) sb.AppendLine($"  * {line.Notes}");
            if (line.IsVoided) sb.AppendLine("  ** VOIDED **");
        }

        Rule();
        Pair("Subtotal", money(SubTotal));
        if (DiscountTotal > 0m) Pair("Discount", "-" + money(DiscountTotal));
        foreach (var tax in Taxes)
            Pair($"{tax.Name} ({tax.RatePercent:0.##}%)", money(tax.TaxAmount));
        if (ServiceCharge > 0m) Pair("Service charge", money(ServiceCharge));
        if (Rounding != 0m) Pair("Rounding", money(Rounding));
        Pair("TOTAL", money(GrandTotal));

        if (Payments.Count > 0)
        {
            Rule();
            foreach (var payment in Payments)
            {
                Pair($"Paid ({payment.Method})", money(payment.Amount));
                if (payment.Tendered > 0m) Pair("Tendered", money(payment.Tendered));
                if (payment.Change > 0m) Pair("Change", money(payment.Change));
                if (!string.IsNullOrWhiteSpace(payment.Reference)) Pair("Reference", payment.Reference!);
            }
            if (BalanceDue > 0m) Pair("BALANCE DUE", money(BalanceDue));
        }

        Rule('=');
        if (!string.IsNullOrWhiteSpace(Footer)) Centered(Footer);
        Centered("Powered by DineFlow AI");
        return sb.ToString();
    }

    /// <summary>
    /// Minimal ESC/POS payload: initialise, print the text block, cut. Enough for any 80mm
    /// thermal printer reachable through a raw port, without pulling in a driver dependency.
    /// </summary>
    public string ToEscPos()
    {
        const char esc = '\u001B';
        const char gs = '\u001D';
        return $"{esc}@{esc}a\u0000{ToPlainText()}{esc}d\u0003{gs}V\u0041\u0003";
    }

    private string FormatMoney(decimal value) =>
        $"{CurrencySymbol} {value.ToString("N2", CultureInfo.InvariantCulture)}";
}
