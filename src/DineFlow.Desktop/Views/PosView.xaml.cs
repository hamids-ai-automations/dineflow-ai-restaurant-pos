using System.Windows;
using System.Windows.Controls;
using DineFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

public partial class PosView : UserControl
{
    public PosViewModel ViewModel { get; }

    public PosView()
    {
        InitializeComponent();
        ViewModel = new PosViewModel(App.Services.GetRequiredService<IServiceScopeFactory>());
        DataContext = ViewModel;
    }

    private async void OnPay(object sender, RoutedEventArgs e)
    {
        if (ViewModel.OrderId is null)
        {
            MessageBox.Show("Open a ticket before taking payment.", "DineFlow AI", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new PaymentWindow(ViewModel.GrandTotal) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        var settled = await ViewModel.SettleAsync(dialog.Method, dialog.Amount, dialog.Tendered, dialog.Reference);
        if (settled)
            MessageBox.Show(ViewModel.StatusMessage, "Payment complete", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(ViewModel.StatusMessage, "Payment not completed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void OnDiscount(object sender, RoutedEventArgs e)
    {
        if (ViewModel.OrderId is null)
        {
            MessageBox.Show("Open a ticket before applying a discount.", "DineFlow AI", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new DiscountWindow(ViewModel.SubTotal) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        await ViewModel.ApplyDiscountAsync(dialog.DiscountType, dialog.Value, dialog.Reason);
        if (!ViewModel.StatusMessage.Contains("applied", StringComparison.OrdinalIgnoreCase))
            MessageBox.Show(ViewModel.StatusMessage, "Discount rejected", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
