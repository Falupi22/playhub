using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Tests;

public class TicTacToeBoardTests
{
    [Fact]
    public void Row_of_three_wins_on_classic_board()
    {
        var b = new TicTacToeBoard(3, 3);
        Assert.Null(b.Place(0, 0, Mark.X));
        Assert.Null(b.Place(0, 1, Mark.X));
        Assert.Equal([0, 1, 2], b.Place(0, 2, Mark.X));
    }

    [Fact]
    public void Column_and_both_diagonals_win()
    {
        var col = new TicTacToeBoard(3, 3);
        col.Place(0, 1, Mark.O); col.Place(1, 1, Mark.O);
        Assert.Equal([1, 4, 7], col.Place(2, 1, Mark.O));

        var diag = new TicTacToeBoard(3, 3);
        diag.Place(0, 0, Mark.X); diag.Place(2, 2, Mark.X);
        Assert.Equal([0, 4, 8], diag.Place(1, 1, Mark.X));

        var anti = new TicTacToeBoard(3, 3);
        anti.Place(0, 2, Mark.X); anti.Place(2, 0, Mark.X);
        Assert.Equal([2, 4, 6], anti.Place(1, 1, Mark.X));
    }

    [Fact]
    public void Sequence_shorter_than_board_wins_anywhere_like_the_original_10x10_with_4()
    {
        var b = new TicTacToeBoard(10, 4);
        b.Place(5, 6, Mark.X); b.Place(6, 5, Mark.X); b.Place(7, 4, Mark.X);
        Assert.Equal(4, b.Place(4, 7, Mark.X)!.Count);
    }

    [Fact]
    public void Mixed_marks_and_gaps_do_not_win()
    {
        var b = new TicTacToeBoard(10, 4);
        b.Place(0, 0, Mark.X); b.Place(0, 1, Mark.X); b.Place(0, 2, Mark.O);
        Assert.Null(b.Place(0, 3, Mark.X));
        b.Place(1, 0, Mark.X); b.Place(1, 1, Mark.X); b.Place(1, 3, Mark.X);
        Assert.Null(b.Place(1, 4, Mark.X)); // gap at (1,2)
        Assert.NotNull(b.Place(1, 2, Mark.X)); // filling the gap makes 5 in a row
    }

    [Fact]
    public void Cannot_play_taken_or_outside_cells()
    {
        var b = new TicTacToeBoard(3, 3);
        b.Place(1, 1, Mark.X);
        Assert.Throws<InvalidMoveException>(() => b.Place(1, 1, Mark.O));
        Assert.Throws<InvalidMoveException>(() => b.Place(3, 0, Mark.O));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(21, 4)]
    [InlineData(5, 6)]
    public void Invalid_dimensions_are_rejected(int size, int seq) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TicTacToeBoard(size, seq));
}

public class TicTacToeMatchTests
{
    private static readonly (Guid, string) Alice = (Guid.NewGuid(), "Alice");
    private static readonly (Guid, string) Bob = (Guid.NewGuid(), "Bob");

    [Fact]
    public void Turns_alternate_and_winner_scores()
    {
        var m = new TicTacToeMatch(new TicTacToeSettings(), Alice, Bob);
        Assert.Equal(Alice.Item1, m.CurrentTurn);
        Assert.Throws<InvalidMoveException>(() => m.Play(Bob.Item1, 0, 0));

        m.Play(Alice.Item1, 0, 0); m.Play(Bob.Item1, 1, 0);
        m.Play(Alice.Item1, 0, 1); m.Play(Bob.Item1, 1, 1);
        m.Play(Alice.Item1, 0, 2);

        Assert.Equal(RoundStatus.Won, m.Status);
        Assert.Equal(Alice.Item1, m.WinnerId);
        Assert.Equal(1, m.Players[0].Score);
        Assert.Throws<InvalidMoveException>(() => m.Play(Bob.Item1, 2, 2));
    }

    [Fact]
    public void Next_round_is_started_by_the_other_player()
    {
        var m = new TicTacToeMatch(new TicTacToeSettings(), Alice, Bob);
        m.StartRound();
        Assert.Equal(2, m.Round);
        Assert.Equal(Bob.Item1, m.CurrentTurn);
        m.StartRound();
        Assert.Equal(Alice.Item1, m.CurrentTurn);
    }

    [Fact]
    public void Full_board_without_line_is_a_draw()
    {
        var m = new TicTacToeMatch(new TicTacToeSettings(), Alice, Bob);
        // X O X / X O O / O X X
        (int r, int c)[] moves = [(0, 0), (0, 1), (0, 2), (1, 1), (1, 0), (1, 2), (2, 1), (2, 0), (2, 2)];
        foreach (var (r, c) in moves) m.Play(m.CurrentTurn, r, c);
        Assert.Equal(RoundStatus.Draw, m.Status);
        Assert.Equal(1, m.Draws);
    }

    [Fact]
    public void Leaving_forfeits_the_round_to_the_opponent()
    {
        var m = new TicTacToeMatch(new TicTacToeSettings(), Alice, Bob);
        m.Forfeit(Alice.Item1);
        Assert.Equal(RoundStatus.Forfeit, m.Status);
        Assert.Equal(Bob.Item1, m.WinnerId);
        Assert.Equal(1, m.Players[1].Score);
    }

    [Fact]
    public void Settings_are_clamped()
    {
        var s = new TicTacToeSettings(50, 50).Validate();
        Assert.Equal(20, s.BoardSize);
        Assert.Equal(8, s.Sequence);
        Assert.Equal(new TicTacToeSettings(3, 3), new TicTacToeSettings(1, 9).Validate());
    }
}
