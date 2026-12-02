using System;
using System.Windows;
using DineFlow.Domain.Enums;

namespace DineFlow.Desktop;

public partial class DiscountWindow : Window
{
    private readonly decimal _subTotal;

    public DiscountWindow(decimal subTotal)
    {
        InitializeComponent();
        _subTotal = subTotal;

        TypeBox.ItemsSource = Enum.GetValues<DiscountType>();
        TypeBox.SelectedItem = DiscountType.Percentage;
        ContextText.Text = $"Ticket subtotal {Common.AppSession.CurrencySymbol} {subTotal:N2}";
    }

    public DiscountType DiscountType { get; private set; } = DiscountType.Percentage;
    public decimal Value { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (TypeBox.SelectedItem is not DiscountType type)
        {
            ShowError("Choose a discount type.");
            return;
        }

        if (!decimal.TryParse(ValueBox.Text, out var value) || value <= 0)
        {
            ShowError("Enter a value greater than zero.");
            return;
        }

        if (type == DiscountType.Percentage && value > 100)
        {
            ShowError("A percentage discount cannot exceed 100%.");
            return;
        }

        if (type == DiscountType.FixedAmount && value > _subTotal)
        {
            ShowError("A fixed discount cannot exceed the subtotal.");
            return;
        }

        if (string.IsNullOrWhiteSpace(ReasonBox.Text))
        {
            ShowError("A reason is required.");
            return;
        }

        DiscountType = type;
        Value = value;
        Reason = ReasonBox.Text.Trim();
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
