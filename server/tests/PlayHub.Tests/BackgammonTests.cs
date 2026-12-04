using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Tests;

public class BackgammonTests
{
    private static readonly Dictionary<int, int> None = [];

    [Fact]
    public void Initial_position_has_15_checkers_each_and_167_pips()
    {
        var b = BackgammonBoard.Initial();
        foreach (var c in new[] { BgColor.White, BgColor.Black })
        {
            Assert.Equal(15, Enumerable.Range(0, 24).Sum(i => b.Count(c, i)));
            Assert.Equal(167, b.PipCount(c));
        }
    }

    [Fact]
    public void Opening_roll_is_never_a_double_and_the_higher_die_starts()
    {
        var rolls = new Queue<int>([4, 4, 2, 5]); // first pair ties and is re-rolled
        var white = Guid.NewGuid();
        var black = Guid.NewGuid();
        var match = new BackgammonMatch((white, "W"), (black, "B"), () => rolls.Dequeue());

        Assert.Equal(black, match.CurrentTurn);
        Assert.Equal([2, 5], match.Dice);
        Assert.Equal(BgPhase.Moving, match.Phase);
    }

    [Fact]
    public void A_checker_on_the_bar_must_enter_first_and_cannot_enter_on_a_made_point()
    {
        // White on the bar; Black holds White's 6-point (index 18) and 5-point... entry points are index 24 - die.
        var board = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [5] = 14 },
            black: new Dictionary<int, int> { [18] = 2, [19] = 2, [0] = 11 },
            whiteBar: 1);

        var steps = BackgammonRules.LegalSteps(board, BgColor.White, [6, 3]);
        Assert.All(steps, s => Assert.Equal(BackgammonBoard.Bar, s.From));
        Assert.DoesNotContain(steps, s => s.Die == 6);        // index 18 is blocked
        Assert.Contains(steps, s => s.Die == 3 && s.To == 21);

        Assert.Empty(BackgammonRules.LegalSteps(board, BgColor.White, [6, 5])); // 18 and 19 both blocked
    }

    [Fact]
    public void Landing_on_a_single_checker_hits_it_to_the_bar()
    {
        var board = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [10] = 15 },
            black: new Dictionary<int, int> { [7] = 1, [23] = 14 });

        Assert.True(board.Apply(BgColor.White, new BgMove(10, 7, 3)));
        Assert.Equal(1, board.BarCount(BgColor.Black));
        Assert.Equal(1, board.Count(BgColor.White, 7));
        Assert.Equal(0, board.Count(BgColor.Black, 7));
    }

    [Fact]
    public void Both_dice_must_be_used_when_possible()
    {
        // White A on index 13 and C on index 9, the rest borne off. Black blocks index 10 and index 0.
        // C 9->3 with the 6 would leave the 3 unplayable, so it is not allowed; A 13->7 then a 3 is.
        var board = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [13] = 1, [9] = 1 },
            black: new Dictionary<int, int> { [10] = 2, [0] = 2, [23] = 11 });

        var steps = BackgammonRules.LegalSteps(board, BgColor.White, [6, 3]);
        Assert.Contains(new BgMove(13, 7, 6), steps);
        Assert.Contains(new BgMove(9, 6, 3), steps);
        Assert.DoesNotContain(new BgMove(9, 3, 6), steps);
    }

    [Fact]
    public void When_only_one_die_can_be_played_it_must_be_the_higher_one()
    {
        // Single White checker on index 10; dice 5 and 3 both playable alone, but index 2 is blocked so not both.
        var board = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [10] = 1 },
            black: new Dictionary<int, int> { [2] = 2, [23] = 13 });

        var steps = BackgammonRules.LegalSteps(board, BgColor.White, [3, 5]);
        Assert.Equal([new BgMove(10, 5, 5)], steps);
    }

    [Fact]
    public void Bearing_off_uses_exact_dice_or_the_farthest_checker_with_a_larger_die()
    {
        var board = BackgammonBoard.FromLayout(
            white: new Dictionary<int, int> { [4] = 1, [2] = 1 },
            black: new Dictionary<int, int> { [23] = 15 });

        // Die 4: the checker on the 5-point moves to the 1-point; the 3-point checker may not bear off (a farther checker exists).
        var fours = BackgammonRules.LegalSteps(board, BgColor.White, [4]);
        Assert.Equal([new BgMove(4, 0, 4)], fours);

        // Die 6: larger than every checker, so the farthest (5-point) bears off.
        var sixes = BackgammonRules.LegalSteps(board, BgColor.White, [6]);
        Assert.Equal([new BgMove(4, BackgammonBoard.Off, 6)], sixes);

        // Not all home: no bearing off.
        var notHome = BackgammonBoard.FromLayout(new Dictionary<int, int> { [8] = 1, [0] = 14 }, new Dictionary<int, int> { [23] = 15 });
        Assert.DoesNotContain(BackgammonRules.LegalSteps(notHome, BgColor.White, [1]), s => s.To == BackgammonBoard.Off);
    }

    [Fact]
    public void Gammon_and_backgammon_are_scored()
    {
        // White has borne off everything (empty layout); Black bore off nothing.
        var gammon = BackgammonBoard.FromLayout(None, new Dictionary<int, int> { [12] = 15 });
        Assert.Equal(BgResult.Gammon, BackgammonMatch.ResultFor(gammon, BgColor.White));

        var backgammon = BackgammonBoard.FromLayout(None, new Dictionary<int, int> { [12] = 14, [3] = 1 }); // index 3 is in White's home
        Assert.Equal(BgResult.Backgammon, BackgammonMatch.ResultFor(backgammon, BgColor.White));

        var single = BackgammonBoard.FromLayout(None, new Dictionary<int, int> { [20] = 10 });
        Assert.Equal(BgResult.Single, BackgammonMatch.ResultFor(single, BgColor.White));
    }

    [Fact]
    public void Undo_restores_the_position_and_turn_cannot_end_with_moves_left()
    {
        var rolls = new Queue<int>([3, 1, 6, 5, 2, 2]);
        var white = Guid.NewGuid();
        var black = Guid.NewGuid();
        var match = new BackgammonMatch((white, "W"), (black, "B"), () => rolls.Dequeue());
        Assert.Equal(white, match.CurrentTurn); // opened 3-1

        var before = match.Board.Key();
        Assert.Throws<InvalidMoveException>(() => match.EndTurn(white));
        match.Move(white, 7, 3);   // 8/5
        match.Undo(white);
        Assert.Equal(before, match.Board.Key());

        match.Move(white, 7, 3);   // 8/5
        match.Move(white, 5, 1);   // 6/5: makes the 5-point
        match.EndTurn(white);
        Assert.Equal(black, match.CurrentTurn);
        Assert.Equal(BgPhase.Rolling, match.Phase);
        Assert.Equal("8/5 6/5", match.LastTurn?.Notation);
        Assert.Throws<InvalidMoveException>(() => match.Move(white, 5, 1));
    }

    [Theory]
    [InlineData(BotDifficulty.Easy, BotDifficulty.Hard)]
    [InlineData(BotDifficulty.Medium, BotDifficulty.Medium)]
    public void Bots_play_complete_legal_games(BotDifficulty whiteLevel, BotDifficulty blackLevel)
    {
        var rng = new Random(42);
        for (int game = 0; game < 5; game++)
        {
            var white = Guid.NewGuid();
            var black = Guid.NewGuid();
            var match = new BackgammonMatch((white, "W"), (black, "B"), () => rng.Next(1, 7));
            var turns = 0;
            while (!match.IsGameOver)
            {
                Assert.True(++turns < 2000, "game did not finish");
                var me = match.Current;
                if (match.Phase == BgPhase.Rolling) match.Roll(me.UserId);
                var play = BackgammonAi.Choose(match.Board, me.Color, match.Remaining, me.Color == BgColor.White ? whiteLevel : blackLevel, rng);
                foreach (var step in play?.Moves ?? [])
                {
                    Assert.Contains(step, match.LegalSteps());
                    match.Move(me.UserId, step.From, step.Die);
                    foreach (var c in new[] { BgColor.White, BgColor.Black })
                        Assert.Equal(15, Enumerable.Range(0, 24).Sum(i => match.Board.Count(c, i)) + match.Board.BarCount(c) + match.Board.OffCount(c));
                    if (match.IsGameOver) break;
                }
                if (!match.IsGameOver) match.EndTurn(me.UserId);
            }
            Assert.NotNull(match.WinnerId);
            Assert.Equal(15, match.Board.OffCount(match.Find(match.WinnerId!.Value)!.Color));
        }
    }

    [Fact]
    public void Hard_bot_beats_a_random_mover_most_of_the_time()
    {
        var rng = new Random(7);
        var wins = 0;
        const int games = 20;
        for (int game = 0; game < games; game++)
        {
            var bot = Guid.NewGuid();
            var random = Guid.NewGuid();
            var match = new BackgammonMatch((bot, "Bot"), (random, "Random"), () => rng.Next(1, 7));
            while (!match.IsGameOver)
            {
                var me = match.Current;
                if (match.Phase == BgPhase.Rolling) match.Roll(me.UserId);
                if (me.UserId == bot)
                {
                    foreach (var step in BackgammonAi.Choose(match.Board, me.Color, match.Remaining, BotDifficulty.Hard, rng)?.Moves ?? [])
                        if (!match.IsGameOver) match.Move(me.UserId, step.From, step.Die);
                }
                else
                {
                    while (!match.IsGameOver && match.LegalSteps() is { Count: > 0 } legal)
                    {
                        var step = legal[rng.Next(legal.Count)];
                        match.Move(me.UserId, step.From, step.Die);
                    }
                }
                if (!match.IsGameOver) match.EndTurn(me.UserId);
            }
            if (match.WinnerId == bot) wins++;
        }
        Assert.True(wins >= 15, $"Hard bot won only {wins}/{games}");
    }

    [Fact]
    public async Task Coach_without_an_ai_model_explains_a_legal_best_play()
    {
        var gateway = new PlayHub.Api.Ai.AiGateway(new PlayHub.Api.Ai.DisabledLlm(), null!, null!,
            Microsoft.Extensions.Options.Options.Create(new PlayHub.Api.AiOptions()), Microsoft.Extensions.Logging.Abstractions.NullLogger<PlayHub.Api.Ai.AiGateway>.Instance);
        var coach = new BackgammonCoach(gateway, Microsoft.Extensions.Logging.Abstractions.NullLogger<BackgammonCoach>.Instance);
        var board = BackgammonBoard.Initial();
        var hint = await coach.HintAsync(board, BgColor.White, [3, 1], CancellationToken.None);

        Assert.False(hint.FromAi);
        Assert.Equal("8/5 6/5", hint.Notation); // the textbook opening 3-1: make the 5-point
        Assert.StartsWith("Play 8/5 6/5.", hint.Text);
        Assert.Contains("5-point", hint.Text);
    }
}

public class TicTacToeAiTests
{
    private static TicTacToeBoard Board(int size, int seq, params (int r, int c, Mark m)[] marks)
    {
        var b = new TicTacToeBoard(size, seq);
        foreach (var (r, c, m) in marks) b.Place(r, c, m);
        return b;
    }

    [Theory]
    [InlineData(BotDifficulty.Easy)]
    [InlineData(BotDifficulty.Medium)]
    [InlineData(BotDifficulty.Hard)]
    public void Takes_an_immediate_win(BotDifficulty level)
    {
        var b = Board(10, 4, (5, 2, Mark.O), (5, 3, Mark.O), (5, 4, Mark.O), (0, 0, Mark.X), (9, 9, Mark.X), (0, 9, Mark.X));
        var move = TicTacToeAi.ChooseMove(b, Mark.O, level, new Random(1));
        Assert.Contains(move, new[] { (5, 1), (5, 5) });
    }

    [Theory]
    [InlineData(BotDifficulty.Medium)]
    [InlineData(BotDifficulty.Hard)]
    public void Blocks_an_immediate_loss(BotDifficulty level)
    {
        var b = Board(3, 3, (0, 0, Mark.X), (0, 1, Mark.X), (1, 1, Mark.O));
        Assert.Equal((0, 2), TicTacToeAi.ChooseMove(b, Mark.O, level, new Random(1)));

        var big = Board(15, 5, (7, 3, Mark.X), (7, 4, Mark.X), (7, 5, Mark.X), (7, 6, Mark.X), (0, 0, Mark.O), (1, 1, Mark.O), (2, 0, Mark.O));
        Assert.Contains(TicTacToeAi.ChooseMove(big, Mark.O, level, new Random(1)), new[] { (7, 2), (7, 7) });
    }

    [Fact]
    public void Hard_never_loses_classic_tic_tac_toe()
    {
        var rng = new Random(3);
        for (int game = 0; game < 60; game++)
        {
            var b = new TicTacToeBoard(3, 3);
            var botMark = game % 2 == 0 ? Mark.X : Mark.O;
            var turn = Mark.X;
            IReadOnlyList<int>? line = null;
            while (line is null && !b.IsFull)
            {
                int r, c;
                if (turn == botMark) (r, c) = TicTacToeAi.ChooseMove(b, botMark, BotDifficulty.Hard, rng);
                else
                {
                    var empty = Enumerable.Range(0, 9).Where(i => b.Cells[i] == Mark.None).ToList();
                    var pick = empty[rng.Next(empty.Count)];
                    (r, c) = (pick / 3, pick % 3);
                }
                line = b.Place(r, c, turn);
                if (line is not null) Assert.Equal(botMark, turn);
                turn = turn == Mark.X ? Mark.O : Mark.X;
            }
        }
    }

    [Fact]
    public void Always_picks_an_empty_cell_on_a_crowded_big_board()
    {
        var rng = new Random(5);
        var b = new TicTacToeBoard(12, 5);
        var turn = Mark.X;
        for (int i = 0; i < 60 && !b.IsFull; i++)
        {
            var (r, c) = TicTacToeAi.ChooseMove(b, turn, (BotDifficulty)(i % 3), rng);
            Assert.Equal(Mark.None, b[r, c]);
            if (b.Place(r, c, turn) is not null) break;
            turn = turn == Mark.X ? Mark.O : Mark.X;
        }
    }
}
