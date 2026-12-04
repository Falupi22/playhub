namespace PlayHub.Api.Games.TicTacToe;

public sealed record TicTacToeSettings(int BoardSize = 3, int Sequence = 3)
{
    public TicTacToeSettings Validate()
    {
        var size = Math.Clamp(BoardSize, TicTacToeBoard.MinSize, TicTacToeBoard.MaxSize);
        var seq = Math.Clamp(Sequence, TicTacToeBoard.MinSequence, Math.Min(size, TicTacToeBoard.MaxSequence));
        return new TicTacToeSettings(size, seq);
    }
}

public enum RoundStatus
{
    Playing,
    Won,
    Draw,
    Forfeit,
}

public sealed class TicTacToePlayer(Guid userId, string name, Mark mark)
{
    public Guid UserId { get; } = userId;
    public string Name { get; } = name;
    public Mark Mark { get; } = mark;
    public int Score { get; set; }
}

/// <summary>A best-of-many series between two players. Each round alternates who starts (as in the original game).</summary>
public sealed class TicTacToeMatch
{
    private int _starterIndex;

    public TicTacToeMatch(TicTacToeSettings settings, (Guid id, string name) first, (Guid id, string name) second)
    {
        Settings = settings.Validate();
        Players = [new TicTacToePlayer(first.id, first.name, Mark.X), new TicTacToePlayer(second.id, second.name, Mark.O)];
        _starterIndex = 0;
        StartRound();
    }

    public TicTacToeSettings Settings { get; }
    public TicTacToePlayer[] Players { get; }
    public TicTacToeBoard Board { get; private set; } = null!;
    public int Round { get; private set; }
    public int Draws { get; private set; }
    public RoundStatus Status { get; private set; }
    public Guid CurrentTurn { get; private set; }
    public Guid? WinnerId { get; private set; }
    public IReadOnlyList<int> WinningLine { get; private set; } = [];
    public DateTimeOffset RoundStartedAt { get; private set; }

    public bool IsRoundOver => Status != RoundStatus.Playing;

    public TicTacToePlayer? Find(Guid userId) => Players.FirstOrDefault(p => p.UserId == userId);
    public TicTacToePlayer Opponent(Guid userId) => Players[0].UserId == userId ? Players[1] : Players[0];

    public void StartRound()
    {
        Board = new TicTacToeBoard(Settings.BoardSize, Settings.Sequence);
        Round++;
        Status = RoundStatus.Playing;
        WinnerId = null;
        WinningLine = [];
        CurrentTurn = Players[_starterIndex].UserId;
        RoundStartedAt = DateTimeOffset.UtcNow;
        _starterIndex = 1 - _starterIndex; // next round the other player starts
    }

    public void Play(Guid userId, int row, int col)
    {
        if (IsRoundOver) throw new InvalidMoveException("This round is over.");
        var player = Find(userId) ?? throw new InvalidMoveException("You are not playing in this match.");
        if (CurrentTurn != userId) throw new InvalidMoveException("It is not your turn.");

        var line = Board.Place(row, col, player.Mark);
        if (line is not null)
        {
            Status = RoundStatus.Won;
            WinnerId = userId;
            WinningLine = line;
            player.Score++;
            return;
        }
        if (Board.IsFull)
        {
            Status = RoundStatus.Draw;
            Draws++;
            return;
        }
        CurrentTurn = Opponent(userId).UserId;
    }

    /// <summary>The player left mid-round: the opponent wins the round.</summary>
    public void Forfeit(Guid leavingUserId)
    {
        if (IsRoundOver || Find(leavingUserId) is null) return;
        var winner = Opponent(leavingUserId);
        Status = RoundStatus.Forfeit;
        WinnerId = winner.UserId;
        winner.Score++;
    }
}
