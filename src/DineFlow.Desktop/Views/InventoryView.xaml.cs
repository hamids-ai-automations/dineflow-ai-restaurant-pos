using System.Windows.Controls;
using DineFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

public partial class InventoryView : UserControl
{
    public InventoryView()
    {
        InitializeComponent();
        DataContext = new InventoryViewModel(App.Services.GetRequiredService<IServiceScopeFactory>());
    }
}
