using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DineFlow.Desktop.Common;
using DineFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();

        BranchText.Text = AppSession.BranchName;
        UserText.Text = $"{AppSession.EmployeeName} · {AppSession.Role}";
        ShiftText.Text = $"Shift opened {DateTime.Now:HH:mm}";

        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("ddd dd MMM  HH:mm:ss");
        ClockText.Text = DateTime.Now.ToString("ddd dd MMM  HH:mm:ss");
        _clock.Start();

        AppEvents.OpenOrderRequested += OnOpenOrderRequested;
        Closed += (_, _) => AppEvents.OpenOrderRequested -= OnOpenOrderRequested;

        Show("pos");
    }

    private async void OnOpenOrderRequested(System.Guid orderId)
    {
        Show("pos");
        NavPos.IsChecked = true;

        if (_views.TryGetValue("pos", out var view) && view is PosView pos)
            await pos.ViewModel.LoadOrderAsync(orderId);
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string key }) return;
        if (!IsLoaded) return;
        Show(key);
    }

    private void Show(string key)
    {
        if (!_views.TryGetValue(key, out var view))
        {
            view = key switch
            {
                "floor" => new FloorView(),
                "inventory" => new InventoryView(),
                "reports" => new ReportsView(),
                "copilot" => new CopilotView(),
                _ => new PosView()
            };
            _views[key] = view;
        }

        Workspace.Content = view;
        PageTitle.Text = key switch
        {
            "floor" => "Floor & tables",
            "inventory" => "Inventory & purchasing",
            "reports" => "Reports & analytics",
            "copilot" => "AI restaurant copilot",
            _ => "Point of sale"
        };
    }

    private void OnSignOut(object sender, RoutedEventArgs e)
    {
        _clock.Stop();
        App.Services.GetRequiredService<DineFlow.Application.Abstractions.IUserContext>().SignOut();

        var login = new LoginWindow();
        if (login.ShowDialog() == true)
        {
            BranchText.Text = AppSession.BranchName;
            UserText.Text = $"{AppSession.EmployeeName} · {AppSession.Role}";
            _views.Clear();
            NavPos.IsChecked = false;
            NavPos.IsChecked = true;
            _clock.Start();
        }
        else
        {
            System.Windows.Application.Current.Shutdown();
        }
    }
}

