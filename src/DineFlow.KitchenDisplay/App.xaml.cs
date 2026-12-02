using System.IO;
using System.Windows;
using DineFlow.Infrastructure.DependencyInjection;
using DineFlow.Infrastructure.Persistence;
using DineFlow.KitchenDisplay.Common;
using DineFlow.KitchenDisplay.ViewModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.KitchenDisplay;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = default!;
    public static int RefreshSeconds { get; private set; } = 8;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "DineFlow Kitchen Display", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        AsyncCommand.OnError = ex =>
            MessageBox.Show(ex.Message, "DineFlow Kitchen Display", MessageBoxButton.OK, MessageBoxImage.Warning);

        var config = BuildConfiguration();
        RefreshSeconds = Math.Max(3, ReadInt(config, "KitchenDisplay:RefreshSeconds", 8));

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddDineFlow(config);
        Services = services.BuildServiceProvider();

        try
        {
            await DatabaseInitializer.InitializeAsync(Services);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The kitchen display could not open the local database.\n\n{ex.Message}",
                "DineFlow Kitchen Display", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var login = new LoginWindow();
        if (login.ShowDialog() == true)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var board = new MainWindow();
            MainWindow = board;
            board.Show();
        }
        else
        {
            Shutdown();
        }
    }

    public static int ReadInt(IConfiguration config, string key, int fallback) =>
        int.TryParse(config[key], out var parsed) ? parsed : fallback;

    private static IConfiguration BuildConfiguration()
    {
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DineFlow");
        Directory.CreateDirectory(dataDirectory);

        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = $"Data Source={Path.Combine(dataDirectory, "dineflow.db")}"
            })
            .Build();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        (Services as IDisposable)?.Dispose();
        base.OnExit(e);
    }
}
