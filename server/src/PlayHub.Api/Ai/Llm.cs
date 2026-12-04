using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Ai;

/// <summary>Who and what a call is for: logged with it, and lets the test bench try another model.</summary>
public sealed record AiContext(Guid? UserId = null, string? RoomCode = null, Guid? EvalRunId = null, string? ModelOverride = null);

/// <param name="System">Instructions. Never put user input here.</param>
/// <param name="User">The user turn; user-provided text goes here, marked as data.</param>
/// <param name="Schema">Optional JSON schema: the reply must be a JSON document matching it.</param>
public sealed record LlmRequest(
    AiFeature Feature,
    string System,
    string User,
    JsonElement? Schema = null,
    int MaxTokens = 200,
    double Temperature = 0.8,
    TimeSpan? Timeout = null,
    AiContext? Context = null);

public sealed record LlmResponse(string? Text, AiOutcome Outcome, int InputTokens = 0, int OutputTokens = 0, string? Error = null)
{
    public static LlmResponse Fail(AiOutcome outcome, string error) => new(null, outcome, Error: error);
}

/// <summary>A text model provider. Implementations never throw for service problems: they report an outcome instead.</summary>
public interface ILlm
{
    bool IsEnabled { get; }
    /// <summary>"Ollama", "Anthropic" or "None".</summary>
    string Provider { get; }
    /// <summary>The configured model.</summary>
    string Model { get; }
    string Name => $"{Provider.ToLowerInvariant()}:{Model}";
    /// <summary>The output-token limit actually sent for a request, so the budget can reserve the worst case.</summary>
    int MaxOutputTokens(string model, int requested) => requested;
    Task<LlmResponse> CompleteAsync(LlmRequest request, string model, CancellationToken ct);
}

public sealed class DisabledLlm : ILlm
{
    public bool IsEnabled => false;
    public string Provider => AiProviders.None;
    public string Model => "none";
    public Task<LlmResponse> CompleteAsync(LlmRequest request, string model, CancellationToken ct) =>
        Task.FromResult(LlmResponse.Fail(AiOutcome.Failed, "AI is turned off"));
}

/// <summary>A local model served by Ollama (https://ollama.com), via its /api/chat endpoint. Free to run.</summary>
public sealed class OllamaLlm(HttpClient http, IOptions<AiOptions> options, ILogger<OllamaLlm> logger) : ILlm
{
    private readonly AiOptions _options = options.Value;

    public bool IsEnabled => true;
    public string Provider => AiProviders.Ollama;
    public string Model => _options.OllamaModel;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, string model, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(request.Timeout ?? TimeSpan.FromSeconds(_options.ChatTimeoutSeconds));
        try
        {
            var body = new OllamaChatRequest(
                model,
                [new("system", request.System), new("user", request.User)],
                Stream: false,
                Think: false,
                KeepAlive: _options.OllamaKeepAlive,
                Format: request.Schema,
                Options: new(request.Temperature, request.MaxTokens));
            using var response = await http.PostAsJsonAsync("api/chat", body, OllamaJson, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                var error = Truncate(await response.Content.ReadAsStringAsync(cts.Token), 300);
                logger.LogWarning("Ollama returned {Status}: {Body}", (int)response.StatusCode, error);
                return LlmResponse.Fail(AiOutcome.Failed, $"HTTP {(int)response.StatusCode}: {error}");
            }
            var reply = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(OllamaJson, cts.Token);
            var text = reply?.Message?.Content?.Trim();
            return new LlmResponse(
                string.IsNullOrEmpty(text) ? null : text,
                string.IsNullOrEmpty(text) ? AiOutcome.Failed : AiOutcome.Ok,
                reply?.PromptEvalCount ?? 0,
                reply?.EvalCount ?? 0,
                string.IsNullOrEmpty(text) ? "empty answer" : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Ollama ({Model}) timed out", model);
            return LlmResponse.Fail(AiOutcome.TimedOut, "timed out");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            logger.LogWarning("Ollama is not reachable at {Url}: {Error}", _options.OllamaUrl, ex.Message);
            return LlmResponse.Fail(AiOutcome.Failed, Truncate(ex.Message, 300));
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static readonly JsonSerializerOptions OllamaJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record OllamaMessage(string Role, string Content);
    private sealed record OllamaModelOptions(double Temperature, int NumPredict);
    private sealed record OllamaChatRequest(string Model, OllamaMessage[] Messages, bool Stream, bool Think, string KeepAlive, JsonElement? Format, OllamaModelOptions Options);
    private sealed record OllamaChatResponse(OllamaMessage? Message, int? PromptEvalCount, int? EvalCount);
}

/// <summary>Claude through the Anthropic API (paid per token; used when Ai:Provider is "Anthropic").</summary>
public sealed class AnthropicLlm : ILlm
{
    private readonly AnthropicClient? _client;
    private readonly AiOptions _options;
    private readonly ILogger<AnthropicLlm> _logger;

    public AnthropicLlm(IOptions<AiOptions> options, ILogger<AnthropicLlm> logger)
    {
        _options = options.Value;
        _logger = logger;
        if (!string.IsNullOrWhiteSpace(_options.AnthropicApiKey))
            _client = new AnthropicClient { ApiKey = _options.AnthropicApiKey, MaxRetries = 1 };
    }

    public bool IsEnabled => _client is not null;
    public string Provider => AiProviders.Anthropic;
    public string Model => _options.Model;

    /// <summary>Haiku 5.x runs with thinking off. Models that always think need room for it on top of the answer.</summary>
    private static bool CanDisableThinking(string model) => model.StartsWith("claude-haiku-5", StringComparison.OrdinalIgnoreCase);

    public int MaxOutputTokens(string model, int requested) =>
        CanDisableThinking(model) ? Math.Max(requested, 16) : Math.Max(requested + 512, 1024);

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, string model, CancellationToken ct)
    {
        if (_client is null) return LlmResponse.Fail(AiOutcome.Failed, "no API key");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(request.Timeout ?? TimeSpan.FromSeconds(_options.ChatTimeoutSeconds));
        try
        {
            // No temperature: current Claude models reject sampling parameters.
            var parameters = new MessageCreateParams
            {
                Model = model,
                MaxTokens = MaxOutputTokens(model, request.MaxTokens),
                System = request.System,
                Messages = [new UserMessageParam { Content = request.User }],
                OutputConfig = new OutputConfig
                {
                    Effort = Effort.Low,
                    Format = request.Schema is { } schema ? new JsonOutputFormat { Schema = ForClaude(schema) } : null,
                },
            };
            if (CanDisableThinking(model)) parameters = parameters with { Thinking = new ThinkingConfigDisabled() };
            var response = await _client.Messages.Create(parameters, cts.Token);
            var input = (int)response.Usage.InputTokens;
            var output = (int)response.Usage.OutputTokens;
            if (response.StopReason == StopReason.Refusal)
                return new LlmResponse(null, AiOutcome.Refused, input, output, "the model declined");
            var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
            return text.Length == 0
                ? new LlmResponse(null, AiOutcome.Failed, input, output, $"empty answer (stop reason {response.StopReason})")
                : new LlmResponse(text, AiOutcome.Ok, input, output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Anthropic request timed out");
            return LlmResponse.Fail(AiOutcome.TimedOut, "timed out");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Anthropic request failed");
            return LlmResponse.Fail(AiOutcome.Failed, ex.Message.Length > 300 ? ex.Message[..300] : ex.Message);
        }
    }

    /// <summary>Structured outputs support a subset of JSON Schema: drop the array length limits meant for local models.</summary>
    private static Dictionary<string, JsonElement> ForClaude(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;
        Strip(node);
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(node.ToJsonString())!;

        static void Strip(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                o.Remove("maxItems");
                o.Remove("minItems");
                foreach (var (_, child) in o.ToList()) Strip(child);
            }
            else if (n is JsonArray a)
            {
                foreach (var child in a) Strip(child);
            }
        }
    }
}

/// <summary>Loads the local model into memory at start-up so the first bot message is not slow. Not logged, costs nothing.</summary>
public sealed class LlmWarmup(ILlm llm, IOptions<AiOptions> options, ILogger<LlmWarmup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!llm.IsEnabled || options.Value.Provider != AiProviders.Ollama) return;
        var reply = await llm.CompleteAsync(new LlmRequest(AiFeature.BotChat, "Reply with OK.", "ping", MaxTokens: 3, Timeout: TimeSpan.FromSeconds(120)), llm.Model, stoppingToken);
        logger.LogInformation(reply.Outcome == AiOutcome.Ok ? "AI model {Model} is ready" : "AI model {Model} is not available; bots use canned lines", llm.Name);
    }
}
