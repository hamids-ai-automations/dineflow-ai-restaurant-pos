using DineFlow.Application.Receipts;
using Xunit;

namespace DineFlow.Tests;

/// <summary>
/// Receipt rendering is pure, so it can be locked down without a database: the printed totals must
/// always agree with the stored ticket totals, and voided lines must never show money.
/// </summary>
public class ReceiptDocumentTests
{
    private static ReceiptDocument Sample(bool withVoidedLine = false) => new(
        RestaurantName: "DineFlow Lahore",
        BranchName: "DineFlow Lahore",
        Address: "Gulberg III, Lahore",
        Phone: "+92 42 111 000 000",
        CurrencySymbol: "Rs",
        OrderNumber: "20261202-0042",
        OrderType: "DineIn",
        TableName: "H3",
        CashierName: "Ali Ahmed",
        OpenedLocal: new DateTime(2026, 12, 2, 20, 15, 0),
        GuestCount: 2,
        Lines: new[]
        {
            new ReceiptLine("Beef Burger", "Regular", 2m, 650m, 1508m, "No onion", new[] { "Extra cheese (+100)" }, false),
            new ReceiptLine("Loaded Fries", null, 1m, 450m, 522m, null, Array.Empty<string>(), false),
            new ReceiptLine("Soft Drink", null, 1m, 200m, 232m, null, Array.Empty<string>(), withVoidedLine)
        },
        Taxes: new[] { new ReceiptTaxLine("GST", 16m, 1950m, 312m) },
        Payments: new[] { new ReceiptPaymentLine("Cash", 2262m, 2300m, 38m, null) },
        SubTotal: 1950m,
        DiscountTotal: 0m,
        ServiceCharge: 0m,
        TaxTotal: 312m,
        Rounding: 0m,
        GrandTotal: 2262m,
        PaidTotal: 2262m,
        ChangeGiven: 38m,
        Footer: "Thank you for dining with DineFlow AI");

    [Fact]
    public void PlainText_PrintsHeaderTotalsAndFooter()
    {
        var text = Sample().ToPlainText();

        Assert.Contains("20261202-0042", text);
        Assert.Contains("H3", text);
        Assert.Contains("Ali Ahmed", text);
        Assert.Contains("TOTAL", text);
        Assert.Contains("GST (16%)", text);
        Assert.Contains("Thank you for dining with DineFlow AI", text);
    }

    [Fact]
    public void PlainText_EveryLineStaysWithinTheConfiguredWidth()
    {
        var text = Sample().ToPlainText(width: 42);

        foreach (var line in text.Split('\n'))
            Assert.True(line.TrimEnd('\r').Length <= 42, $"Line too long: '{line}'");
    }

    [Fact]
    public void PlainText_VoidedLineIsMarkedAndNotCharged()
    {
        var lines = Sample(withVoidedLine: true).ToPlainText().Split('\n');
        var drinkIndex = Array.FindIndex(lines, l => l.Contains("Soft Drink"));

        Assert.True(drinkIndex >= 0);
        Assert.Contains("VOIDED", lines[drinkIndex + 1]);
        Assert.Contains("Rs 0.00", lines[drinkIndex]);
    }

    [Fact]
    public void BalanceDue_IsZeroWhenTicketIsFullyPaid()
    {
        Assert.Equal(0m, Sample().BalanceDue);
    }

    [Fact]
    public void BalanceDue_ReflectsOutstandingAmountOnPartiallyPaidTicket()
    {
        var document = Sample() with { PaidTotal = 1000m };

        Assert.Equal(1262m, document.BalanceDue);
    }

    [Fact]
    public void ToEscPos_StartsWithInitialiseAndEndsWithCut()
    {
        var payload = Sample().ToEscPos();

        Assert.StartsWith("\u001B@", payload);
        Assert.EndsWith("\u001DVA\u0003", payload);
        Assert.Contains("20261202-0042", payload);
    }
}
