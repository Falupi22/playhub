using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PlayHub.Api;
using PlayHub.Api.Ai;
using PlayHub.Api.Games.AiGames;

namespace PlayHub.Tests;

public class TwentyQuestionsRulesTests
{
    private static readonly Guid Ana = Guid.NewGuid(), Ben = Guid.NewGuid();

    private static TwentyQuestionsGame Game() =>
        new([(Ana, "Ana"), (Ben, "Ben")], new Random(1), new TwentyQSecret("ice cream", "food", "gelato"));

    [Theory]
    [InlineData("Ice cream", true)]
    [InlineData("an ice-cream", true)]
    [InlineData("ICE CREAMS", true)]
    [InlineData("gelato", true)]
    [InlineData("cream", false)]
    [InlineData("frozen yogurt", false)]
    public void Guesses_match_the_secret_and_its_aliases_loosely(string guess, bool correct) =>
        Assert.Equal(correct, Game().IsSecret(guess));

    [Fact]
    public void A_yes_to_a_question_naming_the_secret_wins_and_a_wrong_guess_costs_a_question()
    {
        var game = Game();
        var q = game.Ask(Ana, "Is it cold?");
        Assert.Throws<InvalidOperationException>(() => game.Ask(Ben, "Is it sweet?")); // one question at a time
        game.Answer(q.Id, HostAnswer.Yes, null);
        Assert.False(game.IsOver);

        game.Guess(Ben, "a snowman");
        Assert.Equal(18, game.QuestionsLeft);

        var named = game.Ask(Ben, "Is it an ice cream?");
        game.Answer(named.Id, HostAnswer.Yes, null);
        Assert.True(game.IsOver);
        Assert.Equal(Ben, game.WinnerId);
    }

    [Fact]
    public void A_question_the_host_could_not_answer_is_given_back()
    {
        var game = Game();
        var q = game.Ask(Ana, "Is it cold?");
        game.Withdraw(q.Id);
        Assert.Equal(TwentyQuestionsGame.Questions, game.QuestionsLeft);
        Assert.Empty(game.Log);
    }

    [Fact]
    public void Running_out_of_questions_ends_the_game_without_a_winner()
    {
        var game = Game();
        for (var i = 0; i < TwentyQuestionsGame.Questions; i++) game.Guess(Ana, "pizza");
        Assert.True(game.IsOver);
        Assert.Null(game.WinnerId);
    }
}

public class StoryDuelRulesTests
{
    [Fact]
    public void The_judged_line_joins_the_story_and_scores_and_the_ai_counts_in_the_standings()
    {
        var ana = Guid.NewGuid();
        var game = new StoryDuelGame([(ana, "Ana")], rounds: 2, TimeSpan.FromSeconds(30), new Random(3));
        game.Submit(ana, "A duck applied for the job.");
        game.SetAiEntry("The moon called in sick.");
        var entries = game.CloseWriting(new Random(1));
        Assert.Equal(2, entries.Count);
        var aiIndex = entries.ToList().FindIndex(e => e.AuthorId is null);

        game.Judge(entries, aiIndex, "Lunar drama.", true, null);
        Assert.Equal("The moon called in sick.", game.Story[^1].Text);
        Assert.Equal(1, game.AiScore);
        Assert.Throws<InvalidOperationException>(() => game.Submit(ana, "late"));

        game.Advance(DateTimeOffset.UtcNow);
        Assert.Equal(2, game.Round);
        game.Submit(ana, "Everyone cheered.");
        var round2 = game.CloseWriting(new Random(1));
        game.Judge(round2, 0, "Only one.", false, null);
        game.Advance(DateTimeOffset.UtcNow);
        Assert.True(game.IsOver);

        var standings = game.Standings();
        Assert.All(standings, s => Assert.Equal(1, s.Placement)); // 1 - 1: a shared first place
    }
}

/// <summary>A fake model and no pause between Story Duel rounds.</summary>
public sealed class AiGamesFactory : PlayHubFactory
{
    public FakeLlm Llm { get; } = new(AiProviders.Ollama, "gemma4:e2b");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:MaxCallsPerMinute", "1000");
        builder.UseSetting("Games:StoryResultsSeconds", "0");
        builder.ConfigureTestServices(s => s.AddSingleton<ILlm>(Llm));
    }
}

public class AiGamesTests(AiGamesFactory factory) : IClassFixture<AiGamesFactory>
{
    [Fact]
    public async Task Twenty_questions_can_be_played_alone_against_the_ai_host()
    {
        await using var tal = await factory.LoginAsync($"Tal{Guid.NewGuid():N}"[..10]);
        await tal.ConnectAsync();
        await tal.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "twentyq" });
        await Assert.ThrowsAsync<HubException>(() => tal.Hub.InvokeAsync("AddBot", "Easy"));
        await tal.Hub.InvokeAsync("StartGame"); // one player is enough

        await tal.Hub.InvokeAsync("TwentyQAsk", "Is it alive?");
        var answered = await tal.WaitForSnapshotAsync(s =>
            s.GetProperty("twentyQ").GetProperty("game") is { ValueKind: JsonValueKind.Object } g
            && g.GetProperty("log").GetArrayLength() == 1 && g.GetProperty("log")[0].GetProperty("answer").ValueKind == JsonValueKind.String);
        var game = answered.GetProperty("twentyQ").GetProperty("game");
        Assert.Equal("Yes", game.GetProperty("log")[0].GetProperty("answer").GetString());
        Assert.Equal(19, game.GetProperty("questionsLeft").GetInt32());
        Assert.Equal(JsonValueKind.Null, game.GetProperty("secret").ValueKind); // hidden while playing

        await tal.Hub.InvokeAsync("TwentyQGuess", "definitely not this");
        var guessed = await tal.WaitForSnapshotAsync(s => s.GetProperty("twentyQ").GetProperty("game").GetProperty("questionsLeft").GetInt32() == 18);
        Assert.False(guessed.GetProperty("twentyQ").GetProperty("game").GetProperty("log")[1].GetProperty("correct").GetBoolean());

        // Giving up ends the round and reveals the answer.
        await tal.Hub.InvokeAsync("TwentyQGiveUp");
        var over = await tal.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Finished");
        var final = over.GetProperty("twentyQ").GetProperty("game");
        Assert.True(final.GetProperty("isOver").GetBoolean());
        Assert.Equal(JsonValueKind.String, final.GetProperty("secret").ValueKind);
        await Assert.ThrowsAsync<HubException>(() => tal.Hub.InvokeAsync("TwentyQGiveUp"));
    }

    [Fact]
    public async Task Story_duel_runs_its_rounds_with_the_ai_writing_and_judging()
    {
        await using var ana = await factory.LoginAsync($"Ana{Guid.NewGuid():N}"[..10]);
        await ana.ConnectAsync();
        await ana.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "storyduel" });
        await ana.Hub.InvokeAsync("UpdateStorySettings", new { rounds = 3, writeSeconds = 30 });
        await ana.Hub.InvokeAsync("StartGame");

        for (var round = 1; round <= 3; round++)
        {
            await ana.WaitForSnapshotAsync(s => s.GetProperty("story").GetProperty("game") is { ValueKind: JsonValueKind.Object } g
                && g.GetProperty("round").GetInt32() == round && g.GetProperty("phase").GetString() == "Writing");
            await ana.Hub.InvokeAsync("StorySubmit", $"Line number {round} arrived wearing a hat.");
        }

        var over = await ana.WaitForSnapshotAsync(s => s.GetProperty("story").GetProperty("game") is { ValueKind: JsonValueKind.Object } g
            && g.GetProperty("phase").GetString() == "Over", timeoutMs: 15000);
        var game = over.GetProperty("story").GetProperty("game");
        Assert.Equal(4, game.GetProperty("story").GetArrayLength()); // the opening + 3 winning lines
        var last = game.GetProperty("lastRound");
        Assert.True(last.GetProperty("judgedByAi").GetBoolean());
        Assert.Equal(2, last.GetProperty("entries").GetArrayLength()); // Ana's line and the AI's
        var standings = game.GetProperty("standings").EnumerateArray().ToList();
        Assert.Equal(3, standings.Sum(s => s.GetProperty("score").GetInt32()));
        Assert.Equal("Finished", over.GetProperty("status").GetString());
    }
}
