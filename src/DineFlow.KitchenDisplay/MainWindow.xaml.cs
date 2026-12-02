using System.Windows;
using System.Windows.Threading;
using DineFlow.KitchenDisplay.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.KitchenDisplay;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _refresh = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public KitchenBoardViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();

        var config = App.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var warning = App.ReadInt(config, "KitchenDisplay:WarningMinutes", 8);
        var late = App.ReadInt(config, "KitchenDisplay:LateMinutes", 15);

        ViewModel = new KitchenBoardViewModel(App.Services.GetRequiredService<IServiceScopeFactory>(), warning, late);
        DataContext = ViewModel;

        _refresh.Interval = TimeSpan.FromSeconds(App.RefreshSeconds);
        _refresh.Tick += async (_, _) => await ViewModel.RefreshAsync();
        _refresh.Start();

        _clock.Tick += (_, _) => Title = $"DineFlow Kitchen Display — {DateTime.Now:HH:mm:ss}";
        _clock.Start();

        Loaded += async (_, _) => await ViewModel.RefreshAsync();
        Closed += (_, _) =>
        {
            _refresh.Stop();
            _clock.Stop();
        };
    }
}
