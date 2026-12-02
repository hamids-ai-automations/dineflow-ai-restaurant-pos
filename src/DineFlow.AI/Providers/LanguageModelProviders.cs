using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DineFlow.AI.Abstractions;

namespace DineFlow.AI.Providers;

/// <summary>
/// Offline stand-in used when no API key is configured. The copilot still answers from local
/// analytics; only the prose is more mechanical.
/// </summary>
public sealed class OfflineLanguageModel : ILanguageModel
{
    public string ProviderName => "offline";
    public string ModelName => "deterministic";
    public bool IsAvailable => false;

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default) =>
        Task.FromResult(LlmResponse.Fail("Language model is not configured; deterministic answer used."));
}

/// <summary>
/// OpenAI-compatible chat completion client (works with OpenAI, Azure OpenAI gateways, Ollama,
/// LM Studio, OpenRouter and most local servers). The API key is read from configuration and never
/// written to logs, audit records or the database.
/// </summary>
public sealed class OpenAiCompatibleLanguageModel : ILanguageModel, IDisposable
{
    private readonly HttpClient _http;
    private readonly LanguageModelOptions _options;
    private readonly bool _ownsClient;

    public OpenAiCompatibleLanguageModel(LanguageModelOptions options, HttpClient? httpClient = null)
    {
        _options = options;
        _ownsClient = httpClient is null;
        _http = httpClient ?? new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 120));
    }

    public string ProviderName => string.IsNullOrWhiteSpace(_options.Provider) ? "openai-compatible" : _options.Provider;
    public string ModelName => _options.Model;
    public bool IsAvailable => _options.IsConfigured;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        if (!IsAvailable) return LlmResponse.Fail("Language model is not configured.");

        var endpoint = BuildEndpoint(_options.BaseUrl);

        var messages = new List<object> { new { role = "system", content = request.SystemPrompt } };
        foreach (var m in request.Messages)
            messages.Add(new { role = m.Role, content = m.Content });

        var payload = new
        {
            model = _options.Model,
            temperature = request.Temperature,
            max_tokens = request.MaxTokens,
            messages
        };

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(payload)
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            stopwatch.Stop();

            if (!response.IsSuccessStatusCode)
            {
                // Only the status code and a short, scrubbed message leave this method.
                return LlmResponse.Fail($"Provider returned HTTP {(int)response.StatusCode}: {Scrub(body)}");
            }

            var parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(body, JsonOptions);
            var text = parsed?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();

            if (string.IsNullOrWhiteSpace(text))
                return LlmResponse.Fail("Provider returned an empty completion.");

            return new LlmResponse(
                true,
                text,
                parsed?.Usage?.PromptTokens ?? 0,
                parsed?.Usage?.CompletionTokens ?? 0,
                null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return LlmResponse.Fail($"Provider timed out after {_http.Timeout.TotalSeconds:0}s.");
        }
        catch (Exception ex)
        {
            return LlmResponse.Fail($"Provider call failed: {ex.GetType().Name}");
        }
    }

    private static string BuildEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.TrimEnd('/');
        return trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"{trimmed}/chat/completions";
    }

    private static string Scrub(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "no details";
        var compact = body.Replace("\r", " ").Replace("\n", " ").Trim();
        return compact.Length <= 200 ? compact : compact[..200] + "...";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }

    private sealed class ChatCompletionResponse
    {
        [JsonPropertyName("choices")] public List<Choice>? Choices { get; set; }
        [JsonPropertyName("usage")] public Usage? Usage { get; set; }
    }

    private sealed class Choice
    {
        [JsonPropertyName("message")] public Message? Message { get; set; }
        [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
    }

    private sealed class Message
    {
        [JsonPropertyName("role")] public string? Role { get; set; }
        [JsonPropertyName("content")] public string? Content { get; set; }
    }

    private sealed class Usage
    {
        [JsonPropertyName("prompt_tokens")] public int PromptTokens { get; set; }
        [JsonPropertyName("completion_tokens")] public int CompletionTokens { get; set; }
    }
}
