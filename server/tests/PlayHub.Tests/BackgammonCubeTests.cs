using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Tests;

public class BackgammonCubeTests
{
    private static (BackgammonMatch Match, Guid First, Guid Second) NewMatch(Func<DateTimeOffset>? clock = null, TimeSpan? limit = null)
    {
        // Dice cycle 5, 2, 1, 2, 5, 2, 1, 2, ...: the opening roll is 5-2 (White starts) and no roll is ever a double.
        var cycle = new[] { 5, 2, 1, 2 };
        var n = 0;
        var white = Guid.NewGuid();
        var black = Guid.NewGuid();
        var match = new BackgammonMatch((white, "W"), (black, "B"), () => cycle[n++ % cycle.Length], limit, clock);
        return (match, white, black);
    }

    private static void PlayOutTurn(BackgammonMatch m)
    {
        while (m.LegalSteps() is { Count: > 0 } legal) m.Move(m.CurrentTurn, legal[0].From, legal[0].Die);
        m.EndTurn(m.CurrentTurn);
    }

    [Fact]
    public void Accepting_a_double_doubles_the_stakes_and_hands_over_the_cube()
    {
        var (m, white, black) = NewMatch();
        PlayOutTurn(m); // Black to roll

        Assert.False(m.CanDouble(white));
        Assert.True(m.CanDouble(black));
        m.OfferDouble(black);
        Assert.Equal(BgPhase.Doubled, m.Phase);
        Assert.Equal(white, m.ToAct);
        Assert.Throws<InvalidMoveException>(() => m.Roll(black));
        Assert.Throws<InvalidMoveException>(() => m.RespondToDouble(black, accept: true));

        m.RespondToDouble(white, accept: true);
        Assert.Equal(2, m.CubeValue);
        Assert.Equal(white, m.CubeOwner);
        Assert.Equal(BgPhase.Rolling, m.Phase);
        Assert.False(m.CanDouble(black)); // White owns the cube now
        Assert.Throws<InvalidMoveException>(() => m.OfferDouble(black));

        // White can redouble on their next turn.
        m.Roll(black);
        PlayOutTurn(m);
        Assert.True(m.CanDouble(white));
    }

    [Fact]
    public void Declining_a_double_loses_the_game_at_the_current_stakes()
    {
        var (m, white, black) = NewMatch();
        PlayOutTurn(m);
        m.OfferDouble(black);
        m.RespondToDouble(white, accept: true);   // cube 2, owned by White
        m.Roll(black);
        PlayOutTurn(m);
        m.OfferDouble(white);                      // White redoubles to 4
        m.RespondToDouble(black, accept: false);   // Black declines: White wins 2 points

        Assert.True(m.IsGameOver);
        Assert.True(m.Declined);
        Assert.Equal(white, m.WinnerId);
        Assert.Equal(BgResult.Single, m.Result);
        Assert.Equal(2, m.Points);
        Assert.Equal(2, m.Find(white)!.Score);

        m.StartGame();
        Assert.Equal(1, m.CubeValue);
        Assert.Null(m.CubeOwner);
        Assert.False(m.Declined);
    }

    [Fact]
    public void Each_decision_has_a_deadline_and_none_without_a_limit()
    {
        var now = DateTimeOffset.UnixEpoch;
        var (m, white, black) = NewMatch(() => now, TimeSpan.FromSeconds(30));
        Assert.Equal(now.AddSeconds(30), m.Deadline);
        Assert.False(m.IsOverdue(now.AddSeconds(29)));
        Assert.True(m.IsOverdue(now.AddSeconds(30)));

        now = now.AddSeconds(10);
        PlayOutTurn(m);                                  // new decision: Black rolls
        Assert.Equal(now.AddSeconds(30), m.Deadline);
        now = now.AddSeconds(5);
        m.OfferDouble(black);                            // White must answer
        Assert.Equal(now.AddSeconds(30), m.Deadline);
        m.RespondToDouble(white, accept: false);
        Assert.Null(m.Deadline);
        Assert.False(m.IsOverdue(now.AddHours(1)));

        Assert.Null(NewMatch().Match.Deadline);
    }

    [Fact]
    public void Bots_double_when_far_ahead_drop_hopeless_doubles_and_never_double_at_the_start()
    {
        var rng = new Random(1);
        var start = BackgammonBoard.Initial();
        Assert.InRange(BackgammonAi.WinChance(start, BgColor.White), 0.45, 0.55);
        Assert.False(BackgammonAi.ShouldDouble(start, BgColor.White, BotDifficulty.Hard, rng));
        Assert.True(BackgammonAi.ShouldTake(start, BgColor.White, BotDifficulty.Hard, rng));

        // A race: White is home with 30 pips, Black still has 15 checkers at the far side.
        var race = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [0] = 5, [1] = 5, [2] = 5 },
            black: new Dictionary<int, int> { [0 + 12] = 15 });
        Assert.True(BackgammonAi.WinChance(race, BgColor.White) > 0.9);
        Assert.False(BackgammonAi.ShouldTake(race, BgColor.Black, BotDifficulty.Hard, rng));
        Assert.False(BackgammonAi.ShouldTake(race, BgColor.Black, BotDifficulty.Medium, rng));

        // Clearly ahead but not overwhelming: a 12-pip lead in a race (75 vs 87 pips), a classic double and take.
        var lead = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [3] = 5, [4] = 5, [5] = 5 },
            black: new Dictionary<int, int> { [18] = 5, [17] = 5, [20] = 3, [19] = 2 });
        Assert.Equal(87, lead.PipCount(BgColor.Black));
        var p = BackgammonAi.WinChance(lead, BgColor.White);
        Assert.InRange(p, 0.7, 0.93);
        Assert.True(BackgammonAi.ShouldDouble(lead, BgColor.White, BotDifficulty.Hard, rng));
        Assert.True(BackgammonAi.ShouldTake(lead, BgColor.Black, BotDifficulty.Hard, rng));
    }
}

/// <summary>Bots at full speed and a 1-second Backgammon clock.</summary>
public sealed class QuickClockFactory : PlayHubFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Games:BotSpeedFactor", "0");
        builder.UseSetting("Games:BotTickMilliseconds", "20");
        builder.UseSetting("Games:BackgammonTurnSeconds", "1");
    }
}

public class BackgammonClockTests(QuickClockFactory factory) : IClassFixture<QuickClockFactory>
{
    private static JsonElement? Match(JsonElement s) =>
        s.GetProperty("backgammon").GetProperty("match") is { ValueKind: JsonValueKind.Object } m ? m : null;

    [Fact]
    public async Task When_a_player_runs_out_of_time_the_server_plays_their_turn()
    {
        await using var tal = await factory.LoginAsync($"Tal{Guid.NewGuid():N}"[..10]);
        await tal.ConnectAsync();
        await tal.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "backgammon" });
        await tal.Hub.InvokeAsync("AddBot", "Medium");
        await tal.Hub.InvokeAsync("StartGame");

        // Do nothing at all: every time it is our turn, the clock runs out and the server moves for us.
        var mine = await tal.WaitForSnapshotAsync(s => Match(s) is { } m && m.GetProperty("toAct").GetGuid() == tal.Id, 10000);
        var m0 = Match(mine)!.Value;
        Assert.Equal(1, m0.GetProperty("turnSeconds").GetInt32());
        Assert.InRange(m0.GetProperty("timeLeftMs").GetInt32(), 0, 1000);
        var version = mine.GetProperty("version").GetInt64();

        await tal.WaitForSnapshotAsync(s => s.GetProperty("version").GetInt64() > version &&
            Match(s) is { } m && (m.GetProperty("toAct").GetGuid() != tal.Id || m.GetProperty("phase").GetString() == "GameOver"), 10000);
        await tal.WaitForChatAsync(c => c.GetProperty("text").GetString()!.Contains("ran out of time"), 5000);
    }
}
