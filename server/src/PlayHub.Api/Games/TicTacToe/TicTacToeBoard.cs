namespace PlayHub.Api.Games.TicTacToe;

public enum Mark : byte
{
    None = 0,
    X = 1,
    O = 2,
}

/// <summary>
/// An N x N board where K marks in a row (horizontal, vertical or diagonal) win.
/// Ported from "The Ultimate Tic Tac Toe" (flexible board size and sequence), but checks only
/// the lines through the last move instead of scanning the whole board.
/// </summary>
public sealed class TicTacToeBoard
{
    public const int MinSize = 3;
    public const int MaxSize = 20;
    public const int MinSequence = 3;
    public const int MaxSequence = 8;

    private static readonly (int dr, int dc)[] Directions = [(0, 1), (1, 0), (1, 1), (1, -1)];
    private readonly Mark[] _cells;

    public TicTacToeBoard(int size, int sequence)
    {
        if (size is < MinSize or > MaxSize) throw new ArgumentOutOfRangeException(nameof(size));
        if (sequence < MinSequence || sequence > Math.Min(size, MaxSequence)) throw new ArgumentOutOfRangeException(nameof(sequence));
        Size = size;
        Sequence = sequence;
        _cells = new Mark[size * size];
    }

    public int Size { get; }
    public int Sequence { get; }
    public int MoveCount { get; private set; }
    public bool IsFull => MoveCount == _cells.Length;
    public IReadOnlyList<Mark> Cells => _cells;

    public Mark this[int row, int col] => _cells[row * Size + col];

    public bool IsInside(int row, int col) => row >= 0 && col >= 0 && row < Size && col < Size;

    /// <summary>Places a mark. Returns the winning cell indexes if this move wins, otherwise null.</summary>
    public IReadOnlyList<int>? Place(int row, int col, Mark mark)
    {
        if (mark == Mark.None) throw new ArgumentException("Mark must be X or O.", nameof(mark));
        if (!IsInside(row, col)) throw new InvalidMoveException("That cell is outside the board.");
        if (this[row, col] != Mark.None) throw new InvalidMoveException("That cell is already taken.");

        _cells[row * Size + col] = mark;
        MoveCount++;
        return FindWinningLine(row, col);
    }

    /// <summary>Looks for <see cref="Sequence"/> equal marks in a row through (row, col).</summary>
    public IReadOnlyList<int>? FindWinningLine(int row, int col)
    {
        var mark = this[row, col];
        if (mark == Mark.None) return null;

        foreach (var (dr, dc) in Directions)
        {
            var line = new List<int> { row * Size + col };
            // Walk backwards then forwards along the direction.
            for (int sign = -1; sign <= 1; sign += 2)
            {
                int r = row + dr * sign, c = col + dc * sign;
                while (IsInside(r, c) && this[r, c] == mark)
                {
                    line.Add(r * Size + c);
                    r += dr * sign;
                    c += dc * sign;
                }
            }
            if (line.Count >= Sequence)
            {
                line.Sort();
                return line;
            }
        }
        return null;
    }
}

public sealed class InvalidMoveException(string message) : Exception(message);
