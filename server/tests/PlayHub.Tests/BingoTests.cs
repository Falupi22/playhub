using PlayHub.Api.Games.Bingo;

namespace PlayHub.Tests;

public class BingoRulesTests
{
    private static bool[] Marks(int size, params int[] marked)
    {
        var m = new bool[size * size];
        foreach (var i in marked) m[i] = true;
        return m;
    }

    [Fact]
    public void Lines_win_in_line_mode()
    {
        Assert.True(BingoRules.HasBingo(Marks(3, 3, 4, 5), 3, BingoWinMode.Line));   // row
        Assert.True(BingoRules.HasBingo(Marks(3, 2, 5, 8), 3, BingoWinMode.Line));   // column
        Assert.True(BingoRules.HasBingo(Marks(3, 0, 4, 8), 3, BingoWinMode.Line));   // diagonal
        Assert.True(BingoRules.HasBingo(Marks(3, 2, 4, 6), 3, BingoWinMode.Line));   // anti-diagonal
        Assert.False(BingoRules.HasBingo(Marks(3, 0, 1, 5), 3, BingoWinMode.Line));
        Assert.True(BingoRules.HasBingo(Marks(4, 3, 6, 9, 12), 4, BingoWinMode.Line));
    }

    [Fact]
    public void Full_card_needs_every_cell()
    {
        Assert.False(BingoRules.HasBingo(Marks(3, 0, 1, 2, 3, 4, 5, 6, 7), 3, BingoWinMode.FullCard));
        Assert.True(BingoRules.HasBingo(Marks(3, Enumerable.Range(0, 9).ToArray()), 3, BingoWinMode.FullCard));
    }
}

public class BingoGameTests
{
    private static readonly string[] Pool = Enumerable.Range(1, 30).Select(i => $"Word{i}").ToArray();

    private static (BingoGame game, Guid[] ids) NewGame(int players, BingoWinMode mode = BingoWinMode.Line, int seed = 7)
    {
        var ids = Enumerable.Range(0, players).Select(_ => Guid.NewGuid()).ToArray();
        var game = new BingoGame(new BingoSettings(3, mode), Pool, ids.Select((id, i) => (id, $"P{i}")), new Random(seed));
        return (game, ids);
    }

    /// <summary>Draws until the player's whole card is called, marking it.</summary>
    private static void DrawAndMarkAll(BingoGame game, Guid id)
    {
        var card = game.Players[id].Card;
        while (!card.All(w => game.Drawn.Contains(w))) game.Draw();
        for (int i = 0; i < card.Length; i++)
        {
            if (!game.Players[id].Marked[i]) Assert.True(game.ToggleMark(id, i));
        }
    }

    [Fact]
    public void Cards_are_private_random_and_sized()
    {
        var (game, ids) = NewGame(3);
        foreach (var id in ids)
        {
            Assert.Equal(9, game.Players[id].Card.Length);
            Assert.Equal(9, game.Players[id].Card.Distinct().Count());
        }
        Assert.Equal(2, game.TargetWinners);
    }

    [Fact]
    public void Requires_two_players_and_enough_words()
    {
        Assert.Throws<ArgumentException>(() => new BingoGame(new BingoSettings(), Pool, [(Guid.NewGuid(), "Solo")], new Random()));
        Assert.Throws<ArgumentException>(() => new BingoGame(new BingoSettings(5), Pool.Take(20).ToArray(), [(Guid.NewGuid(), "A"), (Guid.NewGuid(), "B")], new Random()));
    }

    [Fact]
    public void Only_called_words_can_be_marked()
    {
        var (game, ids) = NewGame(2);
        var p = game.Players[ids[0]];
        Assert.False(game.ToggleMark(ids[0], 0)); // nothing called yet

        while (!game.Drawn.Contains(p.Card[0])) game.Draw();
        Assert.True(game.ToggleMark(ids[0], 0));
        Assert.True(p.Marked[0]);
        Assert.True(game.ToggleMark(ids[0], 0)); // unmark
        Assert.False(p.Marked[0]);
        Assert.False(game.ToggleMark(ids[0], 99));
    }

    [Fact]
    public void False_claim_is_rejected_and_valid_claim_wins()
    {
        var (game, ids) = NewGame(3);
        Assert.Equal(ClaimOutcome.NotABingo, game.Claim(ids[0]));

        DrawAndMarkAll(game, ids[0]);
        Assert.Equal(ClaimOutcome.Accepted, game.Claim(ids[0]));
        Assert.Equal(1, game.Players[ids[0]].Placement);
        Assert.Equal(ClaimOutcome.AlreadyWon, game.Claim(ids[0]));
        Assert.False(game.IsOver); // 3 players → podium of 2
    }

    [Fact]
    public void Game_ends_when_podium_is_full_and_standings_list_everyone()
    {
        var (game, ids) = NewGame(4);
        Assert.Equal(3, game.TargetWinners);
        DrawAndMarkAll(game, ids[2]);
        game.Claim(ids[2]);
        DrawAndMarkAll(game, ids[0]);
        game.Claim(ids[0]);
        DrawAndMarkAll(game, ids[3]);
        game.Claim(ids[3]);

        Assert.True(game.IsOver);
        Assert.Equal(ClaimOutcome.GameOver, game.Claim(ids[1]));
        var standings = game.Standings();
        Assert.Equal(4, standings.Count);
        Assert.Equal([ids[2], ids[0], ids[3], ids[1]], standings.Select(s => s.UserId));
        Assert.Equal([1, 2, 3, 4], standings.Select(s => s.Placement));
        Assert.False(standings[3].IsWinner);
    }

    [Fact]
    public void Two_player_game_ends_at_first_bingo()
    {
        var (game, ids) = NewGame(2);
        DrawAndMarkAll(game, ids[1]);
        Assert.Equal(ClaimOutcome.Accepted, game.Claim(ids[1]));
        Assert.True(game.IsOver);
    }

    [Fact]
    public void Game_ends_when_players_leave_and_leavers_rank_last()
    {
        var (game, ids) = NewGame(3);
        game.Draw();
        game.PlayerLeft(ids[0]);
        Assert.False(game.IsOver);
        game.PlayerLeft(ids[1]);
        Assert.True(game.IsOver);
        var standings = game.Standings();
        Assert.Equal(ids[2], standings[0].UserId);
        Assert.True(standings[1].Left && standings[2].Left);
    }

    [Fact]
    public void Draw_returns_null_when_pool_is_exhausted()
    {
        var (game, _) = NewGame(2);
        for (int i = 0; i < Pool.Length; i++) Assert.NotNull(game.Draw());
        Assert.Null(game.Draw());
        Assert.True(game.IsOver);
    }

    [Fact]
    public void Settings_are_clamped_and_theme_trimmed()
    {
        var s = new BingoSettings(9, (BingoWinMode)42, 999, "   " + new string('x', 100)).Validate();
        Assert.Equal(5, s.CardSize);
        Assert.Equal(BingoWinMode.Line, s.WinMode);
        Assert.Equal(20, s.DrawIntervalSeconds);
        Assert.Equal(40, s.Theme.Length);
    }
}

public class BingoWordServiceTests
{
    [Fact]
    public void Sanitize_drops_duplicates_long_and_control_characters()
    {
        var words = BingoWordService.SanitizeWords(["  Lion ", "lion", "Ti\u0007ger", new string('a', 30), "", "Sea   Lion"]);
        Assert.Equal(["Lion", "Tiger", "Sea Lion"], words);
    }

    [Fact]
    public void Theme_is_cleaned_and_normalized()
    {
        Assert.Equal("Space  Cats".Length - 1, BingoWordService.CleanTheme("  Space  Cats\n").Length);
        Assert.Equal("space cats", BingoWordService.Normalize("  Space   CATS "));
    }
}
