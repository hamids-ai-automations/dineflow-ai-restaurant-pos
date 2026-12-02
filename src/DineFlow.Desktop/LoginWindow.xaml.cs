using System;
using System.Linq;
using System.Windows;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Services;
using DineFlow.Desktop.Common;
using DineFlow.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop;

public partial class LoginWindow : Window
{
    public LoginWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => PasswordBox.Focus();
    }

    private async void OnSignIn(object sender, RoutedEventArgs e)
    {
        SignInButton.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;

        try
        {
            using var scope = App.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var result = await auth.LoginAsync(UsernameBox.Text, PasswordBox.Password);

            if (!result.Succeeded || result.Value is null)
            {
                ShowError(result.Error ?? "Sign-in failed.");
                return;
            }

            var user = result.Value;
            var branch = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
                .Repository<Branch>().FirstOrDefaultAsync(b => b.Id == user.BranchId);

            var context = scope.ServiceProvider.GetRequiredService<IUserContext>();
            AppSession.SignIn(context, user.EmployeeId, user.FullName, user.Role, user.BranchId,
                branch?.Name ?? "DineFlow", user.Permissions, branch?.CurrencySymbol ?? "Rs");

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            SignInButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
