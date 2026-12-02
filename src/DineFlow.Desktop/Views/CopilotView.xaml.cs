using System.Windows.Controls;
using System.Windows.Input;
using DineFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.Views;

public partial class CopilotView : UserControl
{
    public CopilotView()
    {
        InitializeComponent();
        DataContext = new CopilotViewModel(App.Services.GetRequiredService<IServiceScopeFactory>());
    }

    private void OnQuestionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not CopilotViewModel vm) return;
        if (vm.AskCommand.CanExecute(null)) vm.AskCommand.Execute(null);
        e.Handled = true;
    }
}
