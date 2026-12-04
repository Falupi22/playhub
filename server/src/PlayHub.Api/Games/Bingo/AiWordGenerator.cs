using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PlayHub.Api.Ai;
using PlayHub.Api.Data;

namespace PlayHub.Api.Games.Bingo;

public sealed record GeneratedWords(IReadOnlyList<string>? Words, Guid? InteractionId);

public interface IWordGenerator
{
    bool IsEnabled { get; }

    /// <summary>
    /// Returns words for a theme (null when the AI service is unavailable or returned nothing usable) and its AI log entry.
    /// <paramref name="avoid"/> lists words already collected, for a follow-up request that tops up a short list.
    /// </summary>
    Task<GeneratedWords> GenerateAsync(string theme, int count, CancellationToken ct, IReadOnlyCollection<string>? avoid = null, AiContext? context = null);

    /// <summary>Records in the AI log that the words were not used.</summary>
    Task RejectAsync(Guid? interactionId, string reason);
}

/// <summary>Asks the configured AI model (local Ollama or Claude) for themed Bingo words, as structured JSON.</summary>
public sealed class AiWordGenerator(AiGateway ai, IOptions<AiOptions> options, ILogger<AiWordGenerator> logger) : IWordGenerator
{
    public const string SystemPrompt =
        "You generate words for a family-friendly multiplayer Bingo game. " +
        "Given a theme, return distinct, well-known words or short phrases (1-3 words, at most 20 characters each) " +
        "that players would clearly associate with the theme. Every word must be different. " +
        "No numbering, no explanations, nothing offensive. Use the language the theme is written in. " +
        "If the theme is inappropriate or unclear, use a safe general interpretation of it.";

    /// <summary>Keeps Hebrew and other non-Latin text readable in the prompt instead of escaped character codes.</summary>
    private static readonly JsonSerializerOptions PromptJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// maxItems stops small local models that start repeating themselves from looping until the token limit.
    /// (Forcing a minimum made them pad the list with repeats, so there is none; the caller tops up instead.)
    /// </summary>
    private static JsonElement SchemaFor(int count) => JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new { words = new { type = "array", items = new { type = "string" }, maxItems = count } },
        required = new[] { "words" },
        additionalProperties = false,
    });

    public bool IsEnabled => ai.IsEnabled;

    public async Task<GeneratedWords> GenerateAsync(string theme, int count, CancellationToken ct, IReadOnlyCollection<string>? avoid = null, AiContext? context = null)
    {
        // The theme is user input: it is passed as data inside the user turn, never as instructions in the system prompt.
        var prompt = $"Theme: {JsonSerializer.Serialize(theme, PromptJson)}\nReturn {count} different words.";
        if (avoid is { Count: > 0 })
            prompt += $"\nThese words are already taken; do not repeat any of them: {JsonSerializer.Serialize(avoid, PromptJson)}";
        var reply = await ai.CompleteAsync(new LlmRequest(
            AiFeature.BingoWords,
            SystemPrompt,
            prompt,
            SchemaFor(count),
            MaxTokens: 1500,
            Temperature: 0.7,
            Timeout: TimeSpan.FromSeconds(options.Value.TimeoutSeconds),
            Context: context), ct);
        if (reply.Text is null) return new GeneratedWords(null, reply.InteractionId);
        try
        {
            using var doc = JsonDocument.Parse(reply.Text);
            var words = doc.RootElement.GetProperty("words").EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .ToList();
            return new GeneratedWords(words, reply.InteractionId);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning("AI returned unusable words for theme {Theme}: {Error}", theme, ex.Message);
            await ai.MarkAsync(reply.InteractionId, AiOutcome.Rejected, $"not the expected JSON: {ex.Message}");
            return new GeneratedWords(null, reply.InteractionId);
        }
    }

    public Task RejectAsync(Guid? interactionId, string reason) => ai.MarkAsync(interactionId, AiOutcome.Rejected, reason);
}
