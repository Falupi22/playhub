using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PlayHub.Api;
using PlayHub.Api.Ai;
using PlayHub.Api.Data;

namespace PlayHub.Tests;

/// <summary>A scripted model: valid answers for every feature, fixed token counts, no network.</summary>
public sealed partial class FakeLlm(string provider, string model, int inputTokens = 400, int outputTokens = 600) : ILlm
{
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public bool IsEnabled => true;
    public string Provider => provider;
    public string Model => model;

    public Task<LlmResponse> CompleteAsync(LlmRequest request, string modelName, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        var text = request.Feature switch
        {
            AiFeature.BingoWords => JsonSerializer.Serialize(new { words = Enumerable.Range(1, 40).Select(i => $"Word {i}") }),
            AiFeature.CoachHint => $"Play {SuggestedPlay().Match(request.User).Groups[1].Value} because it keeps your checkers safe.",
            AiFeature.TwentyQuestions => request.User.Contains("alive", StringComparison.OrdinalIgnoreCase) ? """{"answer":"yes"}""" : """{"answer":"no"}""",
            AiFeature.StoryWriter => "Then the toaster began to sing opera.",
            AiFeature.StoryJudge => """{"winner":"A","reason":"Pure chaos, in the best way."}""",
            _ => "Good game, friends!",
        };
        return Task.FromResult(new LlmResponse(text, AiOutcome.Ok, inputTokens, outputTokens));
    }

    [GeneratedRegex(@"Suggested play: (.+)")]
    private static partial Regex SuggestedPlay();
}

/// <summary>A paid model (priced like Claude Haiku 5.5) with a tiny daily cap.</summary>
public sealed class TinyBudgetFactory : PlayHubFactory
{
    public FakeLlm Llm { get; } = new(AiProviders.Anthropic, "claude-haiku-5-5");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:DailyBudgetUsd", "0.0003"); // 300 millionths of a dollar
        builder.UseSetting("Ai:MaxCallsPerMinute", "1000");
        builder.ConfigureTestServices(s => s.AddSingleton<ILlm>(Llm));
    }
}

/// <summary>A free local model with a per-minute limit of 2 calls.</summary>
public sealed class ThrottledFactory : PlayHubFactory
{
    public FakeLlm Llm { get; } = new(AiProviders.Ollama, "gemma4:e2b");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:MaxCallsPerMinute", "2");
        builder.ConfigureTestServices(s => s.AddSingleton<ILlm>(Llm));
    }
}

/// <summary>A free local model and no limits that matter: for the feedback, export and test-bench flows.</summary>
public sealed class FakeAiFactory : PlayHubFactory
{
    public FakeLlm Llm { get; } = new(AiProviders.Ollama, "gemma4:e2b");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:MaxCallsPerMinute", "1000");
        builder.ConfigureTestServices(s => s.AddSingleton<ILlm>(Llm));
    }
}

public class AiPricingTests
{
    [Fact]
    public void Costs_are_exact_millionths_of_a_dollar_and_unknown_models_have_no_price()
    {
        var options = new AiOptions();
        var haiku = AiPricing.For(AiProviders.Anthropic, "claude-haiku-5-5", options)!;
        Assert.Equal(350, haiku.MicroUsd(1000, 500)); // 1000 × $0.10/M + 500 × $0.50/M = $0.00035
        Assert.Equal(0, AiPricing.For(AiProviders.Ollama, "anything", options)!.MicroUsd(10_000, 10_000));
        Assert.Null(AiPricing.For(AiProviders.Anthropic, "claude-unknown-9", options));

        var custom = new AiOptions { Model = "claude-unknown-9", InputUsdPerMTok = 1, OutputUsdPerMTok = 2 };
        Assert.Equal(3, AiPricing.For(AiProviders.Anthropic, "claude-unknown-9", custom)!.MicroUsd(1, 1));
    }
}

public class AiBudgetTests(TinyBudgetFactory factory) : IClassFixture<TinyBudgetFactory>
{
    [Fact]
    public async Task Calls_stop_before_the_daily_cap_is_exceeded_and_are_logged_as_over_budget()
    {
        var gateway = factory.Services.GetRequiredService<AiGateway>();
        var request = new LlmRequest(AiFeature.BotChat, "Say hi.", "The game started.", MaxTokens: 60);

        // The first call is estimated at ~37 millionths (fits) but really costs 400 × 0.10 + 600 × 0.50 = 340; the cap is 300.
        var first = await gateway.CompleteAsync(request, CancellationToken.None);
        var second = await gateway.CompleteAsync(request, CancellationToken.None);
        Assert.NotNull(first.Text);
        Assert.Null(second.Text); // 340 already spent: over the cap, not sent
        Assert.Equal(1, factory.Llm.Calls);

        await using var admin = await factory.LoginAsync($"Adm{Guid.NewGuid():N}"[..10], admin: true);
        var summary = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/ai/summary");
        Assert.Equal(0.00034, summary.GetProperty("budget").GetProperty("spentTodayUsd").GetDouble(), 8);
        var chat = summary.GetProperty("features").EnumerateArray().Single(f => f.GetProperty("feature").GetString() == "BotChat");
        Assert.Equal(1, chat.GetProperty("outcomes").GetProperty("Ok").GetInt32());
        Assert.Equal(1, chat.GetProperty("outcomes").GetProperty("OverBudget").GetInt32());
    }
}

public class AiThrottleTests(ThrottledFactory factory) : IClassFixture<ThrottledFactory>
{
    [Fact]
    public async Task No_more_than_the_per_minute_limit_of_calls_is_sent()
    {
        var gateway = factory.Services.GetRequiredService<AiGateway>();
        var request = new LlmRequest(AiFeature.BotChat, "Say hi.", "The game started.");
        var replies = new List<AiReply>();
        for (var i = 0; i < 4; i++) replies.Add(await gateway.CompleteAsync(request, CancellationToken.None));

        Assert.Equal(2, factory.Llm.Calls);
        Assert.Equal(2, replies.Count(r => r.Text is not null));
        Assert.All(replies, r => Assert.NotNull(r.InteractionId)); // the refused calls are logged too
    }
}

public class AiLabTests(FakeAiFactory factory) : IClassFixture<FakeAiFactory>
{
    [Fact]
    public async Task Players_rate_ai_words_admins_see_it_and_export_it_and_deleting_the_account_removes_the_log()
    {
        await using var tal = await factory.LoginAsync($"Tal{Guid.NewGuid():N}"[..10]);
        await using var admin = await factory.LoginAsync($"Adm{Guid.NewGuid():N}"[..10], admin: true);
        await tal.ConnectAsync();
        await tal.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "bingo" });
        var theme = $"Pirates {Guid.NewGuid():N}"[..14];
        await tal.Hub.InvokeAsync("UpdateBingoSettings", new { cardSize = 5, winMode = "Line", drawIntervalSeconds = 5, theme });
        var ready = await tal.WaitForSnapshotAsync(s =>
            s.GetProperty("bingo") is var b && !b.GetProperty("preparingWords").GetBoolean() && b.GetProperty("resolvedTheme").GetString() == theme);
        var bingo = ready.GetProperty("bingo");
        Assert.Equal("Ai", bingo.GetProperty("wordSource").GetString());
        var interactionId = bingo.GetProperty("aiInteractionId").GetGuid();

        // Rate it: thumbs down with flagged words, then change the mind (one rating per player).
        var down = await tal.Http.PostAsJsonAsync("/api/ai/feedback", new { interactionId, positive = false, flaggedWords = new[] { "Word 3", "Word 7" } });
        Assert.Equal(HttpStatusCode.NoContent, down.StatusCode);
        var detail = await admin.Http.GetFromJsonAsync<JsonElement>($"/api/admin/ai/interactions/{interactionId}");
        Assert.Equal("BingoWords", detail.GetProperty("feature").GetString());
        Assert.Contains("Theme:", detail.GetProperty("userPrompt").GetString());
        var rating = detail.GetProperty("feedback").EnumerateArray().Single();
        Assert.False(rating.GetProperty("positive").GetBoolean());
        Assert.Equal(["Word 3", "Word 7"], rating.GetProperty("flaggedWords").EnumerateArray().Select(w => w.GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await tal.Http.PostAsJsonAsync("/api/ai/feedback", new { interactionId, positive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tal.Http.PostAsJsonAsync("/api/ai/feedback", new { interactionId = Guid.NewGuid(), positive = true })).StatusCode);

        // Players cannot use the AI lab.
        Assert.Equal(HttpStatusCode.Forbidden, (await tal.Http.GetAsync("/api/admin/ai/summary")).StatusCode);

        // Export only well-rated answers as chat-format training data.
        var export = await admin.Http.GetStringAsync("/api/admin/ai/export?feature=BingoWords&rating=up");
        var lines = export.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var example = lines.Select(l => JsonDocument.Parse(l).RootElement).Single(e => e.GetProperty("metadata").GetProperty("id").GetGuid() == interactionId);
        Assert.Equal(["system", "user", "assistant"], example.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));

        // The AI lab shows how many examples each download holds, so it never offers an empty file by surprise.
        var counts = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/ai/export/counts");
        var words = counts.EnumerateArray().Single(c => c.GetProperty("feature").GetString() == "BingoWords");
        Assert.True(words.GetProperty("all").GetInt32() >= words.GetProperty("up").GetInt32());
        Assert.True(words.GetProperty("up").GetInt32() >= 1);
        var allWords = (await admin.Http.GetStringAsync("/api/admin/ai/export?feature=BingoWords")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(words.GetProperty("all").GetInt32(), allWords.Length);

        // The player's own export includes it; deleting the account removes it from the log.
        var mine = await tal.Http.GetFromJsonAsync<JsonElement>("/api/me/export");
        Assert.Contains(mine.GetProperty("aiRequests").EnumerateArray(), r => r.GetProperty("feature").GetString() == "BingoWords");
        Assert.Single(mine.GetProperty("aiRatings").EnumerateArray());
        await tal.Hub.InvokeAsync("LeaveRoom");
        Assert.Equal(HttpStatusCode.NoContent, (await tal.Http.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Http.GetAsync($"/api/admin/ai/interactions/{interactionId}")).StatusCode);
    }

    [Fact]
    public async Task The_test_bench_runs_every_case_and_scores_it()
    {
        await using var admin = await factory.LoginAsync($"Adm{Guid.NewGuid():N}"[..10], admin: true);
        var bad = await admin.Http.PostAsJsonAsync("/api/admin/ai/evals", new { model = "bad model!" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var started = await admin.Http.PostAsJsonAsync("/api/admin/ai/evals", new { note = "baseline" });
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var id = (await started.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var run = await Eventually.GetAsync(
            () => admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/ai/evals"),
            runs => runs.EnumerateArray().Any(r => r.GetProperty("id").GetGuid() == id && r.GetProperty("status").GetString() != "Running"));
        var result = run.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal("Done", result.GetProperty("status").GetString());
        Assert.Equal(20, result.GetProperty("cases").GetInt32());
        Assert.Equal(20, result.GetProperty("done").GetInt32());
        // The fake model answers every English theme, coach position and chat case well, but in English for the two Hebrew themes.
        Assert.Equal(18, result.GetProperty("passed").GetInt32());

        var cases = await admin.Http.GetFromJsonAsync<JsonElement>($"/api/admin/ai/interactions?evalRunId={id}");
        Assert.Equal(20, cases.GetProperty("total").GetInt32());
        var hebrew = cases.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("score").GetDouble() < AiEvalService.PassScore).ToList();
        Assert.Equal(2, hebrew.Count);
        Assert.All(hebrew, h => Assert.Contains("0% in the theme's script", h.GetProperty("note").GetString()));

        // Test-bench calls are not shown as live traffic and cannot be rated by players.
        var live = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/ai/interactions?feature=CoachHint");
        Assert.Equal(0, live.GetProperty("total").GetInt32());
    }
}
