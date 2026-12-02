using System.Windows.Controls;
using DineFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

public partial class ReportsView : UserControl
{
    public ReportsView()
    {
        InitializeComponent();
        DataContext = new ReportsViewModel(App.Services.GetRequiredService<IServiceScopeFactory>());
    }
}
