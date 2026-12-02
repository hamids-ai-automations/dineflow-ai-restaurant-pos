using System.Windows.Controls;
using DineFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

public partial class FloorView : UserControl
{
    public FloorView()
    {
        InitializeComponent();
        DataContext = new FloorViewModel(App.Services.GetRequiredService<IServiceScopeFactory>());
    }
}
