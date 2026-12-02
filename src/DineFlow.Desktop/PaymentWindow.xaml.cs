using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DineFlow.Domain.Enums;

namespace DineFlow.Desktop;

public partial class PaymentWindow : Window
{
    private readonly decimal _total;

    public PaymentWindow(decimal total)
    {
        InitializeComponent();
        _total = total;

        MethodBox.ItemsSource = Enum.GetValues<PaymentMethod>();
        MethodBox.SelectedItem = PaymentMethod.Cash;

        TotalText.Text = $"Amount due {App_Currency()} {total:N2}";
        AmountBox.Text = total.ToString("0.00");
        TenderedBox.Text = total.ToString("0.00");
        UpdateChange();
    }

    public PaymentMethod Method { get; private set; } = PaymentMethod.Cash;
    public decimal Amount { get; private set; }
    public decimal Tendered { get; private set; }
    public string? Reference { get; private set; }

    private static string App_Currency() => Common.AppSession.CurrencySymbol;

    private void OnMethodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MethodBox.SelectedItem is PaymentMethod method)
        {
            Method = method;
            TenderedBox.IsEnabled = method == PaymentMethod.Cash;
            if (method != PaymentMethod.Cash) TenderedBox.Text = AmountBox.Text;
        }
    }

    private void OnTenderedChanged(object sender, TextChangedEventArgs e) => UpdateChange();

    private void UpdateChange()
    {
        if (!decimal.TryParse(AmountBox.Text, out var amount))
        {
            ChangeText.Text = string.Empty;
            return;
        }

        decimal.TryParse(TenderedBox.Text, out var tendered);
        var change = Math.Max(0m, tendered - amount);
        ChangeText.Text = $"Change due {App_Currency()} {change:N2}";
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (!decimal.TryParse(AmountBox.Text, out var amount) || amount <= 0)
        {
            ShowError("Enter a valid amount.");
            return;
        }

        if (amount > _total)
        {
            ShowError("The amount cannot exceed the balance due.");
            return;
        }

        decimal tendered = amount;
        if (Method == PaymentMethod.Cash && TenderedBox.Text.Length > 0)
        {
            if (!decimal.TryParse(TenderedBox.Text, out tendered) || tendered < amount)
            {
                ShowError("Cash tendered must be at least the amount charged.");
                return;
            }
        }

        Amount = amount;
        Tendered = tendered;
        Reference = string.IsNullOrWhiteSpace(ReferenceBox.Text) ? null : ReferenceBox.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
