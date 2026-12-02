namespace DineFlow.AI.Abstractions;

/// <summary>Structured hints the copilot returns next to plain prose.</summary>
public sealed record CopilotInsight(string Title, string Detail, string Severity = "Info");

/// <summary>
/// A concrete, reviewable next step. Actions are never executed automatically: the operator must
/// press the button, and permission-protected actions are checked again by the caller.
/// </summary>
public sealed record CopilotAction(string Kind, string Label, string? Payload = null, bool RequiresApproval = false);

public sealed record CopilotAnswer(
    string Answer,
    IReadOnlyList<CopilotInsight> Insights,
    IReadOnlyList<CopilotAction> Actions,
    string Intent,
    bool UsedLanguageModel,
    string Provider,
    int LatencyMs,
    string? Warning = null);

public sealed record CopilotRequest(
    Guid BranchId,
    string Question,
    string? EmployeeName = null,
    string? Role = null);

/// <summary>Credentials-free description of the configured language model.</summary>
public sealed record LanguageModelOptions
{
    public bool Enabled { get; init; }
    public string Provider { get; init; } = "openai-compatible";
    public string BaseUrl { get; init; } = "https://api.openai.com/v1";
    public string Model { get; init; } = "gpt-4o-mini";
    public string ApiKey { get; init; } = string.Empty;
    public int TimeoutSeconds { get; init; } = 20;
    public decimal InputCostPer1KTokens { get; init; }
    public decimal OutputCostPer1KTokens { get; init; }

    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(ApiKey);
}

public sealed record LlmMessage(string Role, string Content);

public sealed record LlmRequest(
    string SystemPrompt,
    IReadOnlyList<LlmMessage> Messages,
    double Temperature = 0.2,
    int MaxTokens = 700);

public sealed record LlmResponse(bool Success, string Text, int TokensIn, int TokensOut, string? Error)
{
    public static LlmResponse Fail(string error) => new(false, string.Empty, 0, 0, error);
}

/// <summary>
/// Thin abstraction over a chat completion endpoint. Implementations must never log prompts that
/// contain customer data, and must always honour cancellation.
/// </summary>
public interface ILanguageModel
{
    string ProviderName { get; }
    string ModelName { get; }
    bool IsAvailable { get; }
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default);
}

/// <summary>The restaurant copilot surface consumed by the desktop UI and the HTTP API.</summary>
public interface IRestaurantCopilot
{
    Task<CopilotAnswer> AskAsync(CopilotRequest request, CancellationToken ct = default);
    Task<CopilotAnswer> GetDailyBriefingAsync(Guid branchId, CancellationToken ct = default);
}
