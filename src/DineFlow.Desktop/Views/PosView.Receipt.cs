using System.Diagnostics;
using System.IO;
using System.Windows;
using DineFlow.Application.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

/// <summary>
/// Receipt printing for the POS screen. Kept in its own partial file so the view stays small and the
/// printing concern (build document, persist a text copy, hand it to the OS default handler) is
/// easy to find and to replace with a raw thermal printer later.
/// </summary>
public partial class PosView
{
    private async void OnReceipt(object sender, RoutedEventArgs e)
    {
        if (ViewModel.OrderId is not { } orderId)
        {
            MessageBox.Show("Open a ticket before printing a receipt.", "DineFlow AI",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        using var scope = App.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var receipts = scope.ServiceProvider.GetRequiredService<ReceiptService>();
        var result = await receipts.BuildAsync(orderId);

        if (!result.Succeeded || result.Value is null)
        {
            MessageBox.Show(result.Error ?? "The receipt could not be generated.", "DineFlow AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DineFlow", "Receipts");
        Directory.CreateDirectory(folder);

        var path = Path.Combine(folder, $"receipt-{result.Value.OrderNumber}.txt");
        await File.WriteAllTextAsync(path, result.Value.ToPlainText());

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Receipt saved to {path}\n\nDefault application could not be opened: {ex.Message}",
                "DineFlow AI", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
