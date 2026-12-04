using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PlayHub.Api.Ai;
using PlayHub.Api.Games.Bingo;

namespace PlayHub.Tests;

/// <summary>Behaves like a small local model: the first answer repeats itself, the follow-up fills the gap.</summary>
public sealed class RepetitiveWordGenerator : IWordGenerator
{
    public List<(int Count, IReadOnlyCollection<string>? Avoid)> Calls { get; } = [];
    public bool IsEnabled => true;

    public List<Guid?> Rejected { get; } = [];

    public Task<GeneratedWords> GenerateAsync(string theme, int count, CancellationToken ct, IReadOnlyCollection<string>? avoid = null, AiContext? context = null)
    {
        lock (Calls) Calls.Add((count, avoid?.ToList()));
        IReadOnlyList<string> words = avoid is null
            ? [.. Enumerable.Range(1, 6).Select(i => $"Piece {i}"), .. Enumerable.Repeat("Dice", 30)]
            : [.. Enumerable.Range(1, 20).Select(i => $"Move {i}"), "Piece 1"];
        return Task.FromResult(new GeneratedWords(words, Guid.NewGuid()));
    }

    public Task RejectAsync(Guid? interactionId, string reason)
    {
        lock (Rejected) Rejected.Add(interactionId);
        return Task.CompletedTask;
    }
}

public sealed class RepetitiveAiFactory : PlayHubFactory
{
    public RepetitiveWordGenerator Generator { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IWordGenerator>(Generator));
    }
}

public class AiThemeTests(RepetitiveAiFactory factory) : IClassFixture<RepetitiveAiFactory>
{
    [Fact]
    public async Task A_short_ai_word_list_is_topped_up_with_a_second_request_instead_of_falling_back()
    {
        await using var tal = await factory.LoginAsync($"Tal{Guid.NewGuid():N}"[..10]);
        await tal.ConnectAsync();
        await tal.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "bingo" });
        await tal.Hub.InvokeAsync("UpdateBingoSettings", new { cardSize = 5, winMode = "Line", drawIntervalSeconds = 5, theme = "Board game night" });

        var ready = await tal.WaitForSnapshotAsync(s =>
            s.GetProperty("bingo") is var b && !b.GetProperty("preparingWords").GetBoolean() && b.GetProperty("resolvedTheme").GetString() == "Board game night");
        Assert.Equal("Ai", ready.GetProperty("bingo").GetProperty("wordSource").GetString());

        Assert.Equal(2, factory.Generator.Calls.Count);
        var followUp = factory.Generator.Calls[1];
        Assert.NotNull(followUp.Avoid);
        Assert.Contains("Dice", followUp.Avoid!);
        Assert.Equal(7, followUp.Avoid!.Count); // 6 pieces + one "Dice": the repeats were dropped
        Assert.Empty(factory.Generator.Rejected); // the topped-up list was used
    }
}
