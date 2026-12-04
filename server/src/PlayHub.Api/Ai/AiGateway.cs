using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Ai;

public sealed record AiPrice(double InputUsdPerMTok, double OutputUsdPerMTok)
{
    /// <summary>Dollars per million tokens times tokens is exactly millionths of a dollar.</summary>
    public long MicroUsd(int inputTokens, int outputTokens) =>
        (long)Math.Ceiling(inputTokens * InputUsdPerMTok + outputTokens * OutputUsdPerMTok);
}

public static class AiPricing
{
    /// <summary>
    /// List prices (US dollars per million input / output tokens) from the Claude models overview.
    /// Claude Haiku 5.5 costs more for prompts over 100K tokens; PlayHub's prompts are a few hundred tokens.
    /// Check https://docs.claude.com for current prices and set Ai:InputUsdPerMTok / Ai:OutputUsdPerMTok if they change.
    /// </summary>
    private static readonly Dictionary<string, AiPrice> Claude = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude-haiku-5-5"] = new(0.10, 0.50),
        ["claude-sonnet-5-5"] = new(2, 10),
        ["claude-opus-5-5"] = new(4, 20),
        ["claude-opus-5"] = new(5, 25),
        ["claude-fable-5-2"] = new(8, 40),
    };

    /// <summary>The price for a model, or null when it is unknown (the call is then refused rather than risk an unbounded bill).</summary>
    public static AiPrice? For(string provider, string model, AiOptions options)
    {
        if (provider == AiProviders.Ollama || provider == AiProviders.None) return new AiPrice(0, 0);
        if (options.InputUsdPerMTok is { } input && options.OutputUsdPerMTok is { } output && model == options.Model) return new AiPrice(input, output);
        return Claude.GetValueOrDefault(model);
    }

    /// <summary>Generous token estimate for budgeting before the call (non-Latin scripts take more tokens per character).</summary>
    public static int EstimateInputTokens(LlmRequest r) =>
        (r.System.Length + r.User.Length + (r.Schema?.GetRawText().Length ?? 0)) / 2 + 50;
}

public enum AiGate
{
    Ok,
    OverBudget,
    Throttled,
}

/// <summary>
/// Tracks AI spending for the current UTC day and month (seeded from the call log) and the calls in the last minute.
/// Each call reserves its worst-case cost first, so concurrent calls can never overshoot the cap together.
/// Single-instance: with several app instances each would enforce its own share.
/// </summary>
public sealed class AiBudget(IServiceScopeFactory scopes, IOptions<AiOptions> options, TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _load = new(1, 1);
    private readonly Queue<DateTimeOffset> _recentCalls = new();
    private DateOnly? _day;
    private long _spentToday, _spentMonth, _reserved;

    public sealed record Status(double SpentTodayUsd, double SpentMonthUsd, double DailyBudgetUsd, double MonthlyBudgetUsd, int CallsLastMinute, int MaxCallsPerMinute);

    public async Task<Status> GetStatusAsync(CancellationToken ct)
    {
        await EnsureCurrentAsync(ct);
        var o = options.Value;
        lock (_gate)
        {
            Prune(clock.GetUtcNow());
            return new Status(_spentToday / 1e6, _spentMonth / 1e6, o.DailyBudgetUsd, o.MonthlyBudgetUsd, _recentCalls.Count, o.MaxCallsPerMinute);
        }
    }

    public async Task<AiGate> TryReserveAsync(long worstCaseMicroUsd, CancellationToken ct)
    {
        await EnsureCurrentAsync(ct);
        var o = options.Value;
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            Prune(now);
            if (_recentCalls.Count >= o.MaxCallsPerMinute) return AiGate.Throttled;
            if (worstCaseMicroUsd > 0)
            {
                var daily = (long)(o.DailyBudgetUsd * 1e6);
                var monthly = (long)(o.MonthlyBudgetUsd * 1e6);
                if (_spentToday + _reserved + worstCaseMicroUsd > daily || _spentMonth + _reserved + worstCaseMicroUsd > monthly)
                    return AiGate.OverBudget;
            }
            _reserved += worstCaseMicroUsd;
            _recentCalls.Enqueue(now);
            return AiGate.Ok;
        }
    }

    /// <summary>Replaces the reservation with what the call actually cost.</summary>
    public void Settle(long reservedMicroUsd, long actualMicroUsd)
    {
        lock (_gate)
        {
            _reserved -= reservedMicroUsd;
            _spentToday += actualMicroUsd;
            _spentMonth += actualMicroUsd;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        while (_recentCalls.Count > 0 && now - _recentCalls.Peek() > TimeSpan.FromMinutes(1)) _recentCalls.Dequeue();
    }

    /// <summary>Loads today's and this month's spending from the log at start-up and whenever the UTC day changes.</summary>
    private async Task EnsureCurrentAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (_day == today) return;
        await _load.WaitAsync(ct);
        try
        {
            if (_day == today) return;
            var dayStart = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var monthStart = new DateTimeOffset(today.Year, today.Month, 1, 0, 0, 0, TimeSpan.Zero);
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var month = await db.AiInteractions.Where(a => a.CreatedAt >= monthStart).Select(a => new { a.CreatedAt, a.CostMicroUsd }).ToListAsync(ct);
            lock (_gate)
            {
                _spentMonth = month.Sum(a => a.CostMicroUsd);
                _spentToday = month.Where(a => a.CreatedAt >= dayStart).Sum(a => a.CostMicroUsd);
                _day = today;
            }
        }
        finally
        {
            _load.Release();
        }
    }
}

public sealed record AiReply(string? Text, Guid? InteractionId);

/// <summary>
/// The only way features talk to the AI model. Every call is priced, checked against the spending caps and the
/// per-minute limit, sent, and written to the AI call log (prompt, answer, tokens, cost, latency, outcome).
/// </summary>
public sealed class AiGateway(ILlm llm, AiBudget budget, IServiceScopeFactory scopes, IOptions<AiOptions> options, ILogger<AiGateway> logger)
{
    private const int MaxSystem = 4000, MaxUser = 8000, MaxResponse = 8000, MaxNote = 500;

    public bool IsEnabled => llm.IsEnabled;
    public string Provider => llm.Provider;
    public string Model => llm.Model;

    public async Task<AiReply> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        if (!llm.IsEnabled) return new AiReply(null, null);
        var model = request.Context?.ModelOverride ?? llm.Model;
        var price = AiPricing.For(llm.Provider, model, options.Value);
        if (price is null)
        {
            var id = await WriteAsync(request, model, LlmResponse.Fail(AiOutcome.Failed, $"no price known for {model}: set Ai:InputUsdPerMTok and Ai:OutputUsdPerMTok"), 0, 0);
            return new AiReply(null, id);
        }

        var worst = price.MicroUsd(AiPricing.EstimateInputTokens(request), llm.MaxOutputTokens(model, request.MaxTokens));
        var gate = await budget.TryReserveAsync(worst, ct);
        if (gate != AiGate.Ok)
        {
            var (outcome, note) = gate == AiGate.OverBudget
                ? (AiOutcome.OverBudget, "spending cap reached; fallback used")
                : (AiOutcome.Throttled, "too many AI calls this minute; fallback used");
            logger.LogWarning("AI call for {Feature} not sent: {Reason}", request.Feature, note);
            return new AiReply(null, await WriteAsync(request, model, LlmResponse.Fail(outcome, note), 0, 0));
        }

        var watch = Stopwatch.StartNew();
        var actual = worst; // if the provider throws, assume the worst was billed
        LlmResponse response;
        try
        {
            response = await llm.CompleteAsync(request, model, ct);
            actual = price.MicroUsd(response.InputTokens, response.OutputTokens);
        }
        finally
        {
            budget.Settle(worst, actual);
        }
        var interactionId = await WriteAsync(request, model, response, (int)watch.ElapsedMilliseconds, actual);
        return new AiReply(response.Outcome == AiOutcome.Ok ? response.Text : null, interactionId);
    }

    /// <summary>Records that our own checks rejected an answer, or a test-bench verdict.</summary>
    public async Task MarkAsync(Guid? interactionId, AiOutcome outcome, string? note, double? score = null)
    {
        if (interactionId is not { } id) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trimmed = Trim(note, MaxNote);
            await db.AiInteractions.Where(a => a.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Outcome, outcome)
                .SetProperty(a => a.Note, trimmed)
                .SetProperty(a => a.Score, score));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not update AI log entry {Id}", id);
        }
    }

    private async Task<Guid?> WriteAsync(LlmRequest request, string model, LlmResponse response, int latencyMs, long costMicroUsd)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entry = new AiInteraction
            {
                Feature = request.Feature,
                Provider = llm.Provider,
                Model = Trim(model, 64)!,
                SystemPrompt = Trim(request.System, MaxSystem)!,
                UserPrompt = Trim(request.User, MaxUser)!,
                Response = Trim(response.Text, MaxResponse),
                Outcome = response.Outcome,
                Note = Trim(response.Error, MaxNote),
                LatencyMs = latencyMs,
                InputTokens = response.InputTokens,
                OutputTokens = response.OutputTokens,
                CostMicroUsd = costMicroUsd,
                UserId = request.Context?.UserId,
                RoomCode = request.Context?.RoomCode,
                EvalRunId = request.Context?.EvalRunId,
            };
            db.AiInteractions.Add(entry);
            await db.SaveChangesAsync(CancellationToken.None);
            return entry.Id;
        }
        catch (Exception ex)
        {
            // Logging must never break a game feature.
            logger.LogWarning(ex, "Could not write the AI log");
            return null;
        }
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
