using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using DineFlow.AI.Abstractions;
using DineFlow.Application.Security;
using DineFlow.Desktop.Common;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Desktop.ViewModels;

public sealed class ChatBubble
{
    public string Role { get; init; } = "Copilot";
    public string Text { get; init; } = string.Empty;
    public string Meta { get; init; } = string.Empty;
    public bool IsUser { get; init; }
    public bool IsWarning { get; init; }
    public string Background => IsUser ? "#FF1E293B" : "#FF0B1220";
    public string Alignment => IsUser ? "Right" : "Left";
    public System.Windows.HorizontalAlignment BubbleAlignment =>
        IsUser ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left;
    public string TitleColour => IsUser ? "#93C5FD" : "#34D399";
}

/// <summary>Restaurant copilot: grounded answers over live trading facts.</summary>
public sealed class CopilotViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopes;
    private string _question = string.Empty;
    private bool _isThinking;

    public CopilotViewModel(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        AskCommand = new AsyncRelayCommand(AskAsync, () => !string.IsNullOrWhiteSpace(Question) && !IsThinking);
        BriefingCommand = new AsyncRelayCommand(LoadBriefingAsync);
        PromptCommand = new AsyncRelayCommand(p => AskSuggestedAsync(p as string));

        Suggestions = new ObservableCollection<string>
        {
            "How is today going so far?",
            "Which items should I reorder before dinner service?",
            "Where did we lose margin this week?",
            "What should I promote tonight?",
            "Any anomalies in the last few days?"
        };

        _ = LoadBriefingAsync();
    }

    public ObservableCollection<ChatBubble> Messages { get; } = new();
    public ObservableCollection<string> Suggestions { get; }

    public ICommand AskCommand { get; }
    public ICommand BriefingCommand { get; }
    public ICommand PromptCommand { get; }

    public string Question
    {
        get => _question;
        set
        {
            if (SetProperty(ref _question, value))
                (AskCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public bool IsThinking
    {
        get => _isThinking;
        private set
        {
            if (SetProperty(ref _isThinking, value))
                (AskCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadBriefingAsync()
    {
        if (!AppSession.Can(Permissions.AiUse))
        {
            Messages.Add(new ChatBubble { Role = "Copilot", Text = "Your role does not include AI access. Ask an owner or manager to grant it.", IsWarning = true });
            return;
        }

        try
        {
            IsThinking = true;
            using var scope = _scopes.CreateScope();
            var copilot = scope.ServiceProvider.GetRequiredService<IRestaurantCopilot>();
            var answer = await copilot.GetDailyBriefingAsync(AppSession.BranchId);
            Messages.Add(ToBubble(answer));
        }
        catch (Exception ex)
        {
            Messages.Add(new ChatBubble { Role = "Copilot", Text = ex.Message, IsWarning = true });
        }
        finally
        {
            IsThinking = false;
        }
    }

    private async Task AskSuggestedAsync(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return;
        Question = prompt;
        await AskAsync();
    }

    private async Task AskAsync()
    {
        var question = Question?.Trim();
        if (string.IsNullOrWhiteSpace(question)) return;

        Messages.Add(new ChatBubble { Role = AppSession.EmployeeName, Text = question, IsUser = true, Meta = "You" });
        Question = string.Empty;

        if (!AppSession.Can(Permissions.AiUse))
        {
            Messages.Add(new ChatBubble { Role = "Copilot", Text = "Your role does not include AI access.", IsWarning = true });
            return;
        }

        try
        {
            IsThinking = true;
            using var scope = _scopes.CreateScope();
            var copilot = scope.ServiceProvider.GetRequiredService<IRestaurantCopilot>();
            var answer = await copilot.AskAsync(new CopilotRequest(AppSession.BranchId, question, AppSession.EmployeeName, AppSession.Role));
            Messages.Add(ToBubble(answer));
        }
        catch (Exception ex)
        {
            Messages.Add(new ChatBubble { Role = "Copilot", Text = ex.Message, IsWarning = true });
        }
        finally
        {
            IsThinking = false;
        }
    }

    private static ChatBubble ToBubble(CopilotAnswer answer)
    {
        var lines = new System.Collections.Generic.List<string> { answer.Answer };

        foreach (var insight in answer.Insights.Take(4))
            lines.Add($"• {insight.Title}: {insight.Detail}");

        if (answer.Actions.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Suggested next steps:");
            foreach (var action in answer.Actions.Take(3))
                lines.Add($"→ {action.Label}{(action.RequiresApproval ? " (needs approval)" : string.Empty)}");
        }

        if (!string.IsNullOrWhiteSpace(answer.Warning))
            lines.Add($"\nNote: {answer.Warning}");

        var meta = answer.UsedLanguageModel
            ? $"{answer.Intent} · {answer.Provider} · {answer.LatencyMs} ms"
            : $"{answer.Intent} · deterministic facts only · {answer.LatencyMs} ms";

        return new ChatBubble
        {
            Role = "Copilot",
            Text = string.Join(Environment.NewLine, lines),
            Meta = meta,
            IsWarning = !answer.UsedLanguageModel && !string.IsNullOrWhiteSpace(answer.Warning)
        };
    }
}
