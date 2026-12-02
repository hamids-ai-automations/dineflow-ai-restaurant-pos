using System;
using System.IO;
using System.Windows;
using DineFlow.Application.Abstractions;
using DineFlow.Desktop.Common;
using DineFlow.Desktop.Views;
using DineFlow.Infrastructure.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = default!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "DineFlow AI", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var config = BuildConfiguration();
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
            MessageBox.Show($"The local database could not be opened.\n\n{ex.Message}", "DineFlow AI startup",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var login = new LoginWindow();
        if (login.ShowDialog() == true)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var shell = new MainWindow();
            MainWindow = shell;
            shell.Show();
        }
        else
        {
            Shutdown();
        }
    }

    private static IConfiguration BuildConfiguration()
    {
        // Database lives in the user's AppData so an upgrade never destroys live trading data.
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DineFlow");
        Directory.CreateDirectory(dataDirectory);

        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddInMemoryCollection(new System.Collections.Generic.Dictionary<string, string?>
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
