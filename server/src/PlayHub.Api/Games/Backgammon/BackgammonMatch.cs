using System.Security.Cryptography;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Api.Games.Backgammon;

public enum BgPhase
{
    /// <summary>The current player has to roll.</summary>
    Rolling,
    /// <summary>Dice are rolled; the current player moves, then ends the turn.</summary>
    Moving,
    /// <summary>The current player offered a double; the opponent has to accept or decline.</summary>
    Doubled,
    GameOver,
}

public enum BgResult
{
    Single = 1,
    Gammon = 2,
    Backgammon = 3,
}

public sealed class BackgammonPlayer(Guid userId, string name, BgColor color)
{
    public Guid UserId { get; } = userId;
    public string Name { get; } = name;
    public BgColor Color { get; } = color;
    public int Score { get; set; }
}

/// <summary>
/// A series of Backgammon games between two players, with the doubling cube. The server rolls the dice.
/// Moves are validated one checker step at a time; a turn can be undone until the player ends it.
/// Every decision (roll or double, the moves, answering a double) has a deadline when a turn limit is set;
/// the room service plays for whoever runs out of time.
/// </summary>
public sealed class BackgammonMatch
{
    public const int MaxCube = 64;
    private readonly Func<int> _rollDie;
    private readonly TimeSpan? _turnLimit;
    private readonly Func<DateTimeOffset> _clock;
    private BackgammonBoard _turnStart = null!;
    private readonly List<(BgMove Move, bool Hit)> _turnMoves = [];

    public BackgammonMatch(
        (Guid id, string name) white,
        (Guid id, string name) black,
        Func<int>? rollDie = null,
        TimeSpan? turnLimit = null,
        Func<DateTimeOffset>? clock = null)
    {
        _rollDie = rollDie ?? (() => RandomNumberGenerator.GetInt32(1, 7));
        _turnLimit = turnLimit;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Players = [new BackgammonPlayer(white.id, white.name, BgColor.White), new BackgammonPlayer(black.id, black.name, BgColor.Black)];
        StartGame();
    }

    public BackgammonPlayer[] Players { get; }
    public BackgammonBoard Board { get; private set; } = null!;
    public BgPhase Phase { get; private set; }
    public Guid CurrentTurn { get; private set; }
    /// <summary>The dice as rolled (four entries for doubles).</summary>
    public IReadOnlyList<int> Dice { get; private set; } = [];
    /// <summary>Dice not played yet this turn.</summary>
    public List<int> Remaining { get; } = [];
    public int GameNumber { get; private set; }
    /// <summary>Increases every turn; bots use it to know when to plan again.</summary>
    public int TurnNumber { get; private set; }
    public Guid? WinnerId { get; private set; }
    public BgResult? Result { get; private set; }
    public bool Forfeited { get; private set; }
    /// <summary>The game ended because a double was declined.</summary>
    public bool Declined { get; private set; }
    /// <summary>Points the finished game was worth: result (1/2/3) times the cube.</summary>
    public int Points { get; private set; }
    public int CubeValue { get; private set; } = 1;
    /// <summary>Who may double next; null while the cube is in the middle (either player may).</summary>
    public Guid? CubeOwner { get; private set; }
    /// <summary>When the current decision times out; null without a turn limit or when the game is over.</summary>
    public DateTimeOffset? Deadline { get; private set; }
    public TimeSpan? TurnLimit => _turnLimit;
    public DateTimeOffset GameStartedAt { get; private set; }
    public IReadOnlyList<(BgMove Move, bool Hit)> TurnMoves => _turnMoves;
    /// <summary>The previous turn, for "X played 13/7 8/7".</summary>
    public (Guid UserId, string Notation)? LastTurn { get; private set; }

    public bool IsGameOver => Phase == BgPhase.GameOver;
    public BackgammonPlayer? Find(Guid userId) => Players.FirstOrDefault(p => p.UserId == userId);
    public BackgammonPlayer Opponent(Guid userId) => Players[0].UserId == userId ? Players[1] : Players[0];
    public BackgammonPlayer Current => Find(CurrentTurn)!;
    /// <summary>The player who has to act now: the opponent while a double waits for an answer.</summary>
    public Guid ToAct => Phase == BgPhase.Doubled ? Opponent(CurrentTurn).UserId : CurrentTurn;

    public bool CanDouble(Guid userId) =>
        Phase == BgPhase.Rolling && CurrentTurn == userId && (CubeOwner is null || CubeOwner == userId) && CubeValue < MaxCube;

    public IReadOnlyList<BgMove> LegalSteps() =>
        Phase == BgPhase.Moving ? BackgammonRules.LegalSteps(Board, Current.Color, Remaining) : [];

    /// <summary>Opening roll: each side rolls one die until they differ; the higher die starts and plays both numbers.</summary>
    public void StartGame()
    {
        Board = BackgammonBoard.Initial();
        GameNumber++;
        WinnerId = null;
        Result = null;
        Forfeited = false;
        Declined = false;
        Points = 0;
        CubeValue = 1;
        CubeOwner = null;
        LastTurn = null;
        GameStartedAt = DateTimeOffset.UtcNow;

        int white, black;
        do
        {
            white = _rollDie();
            black = _rollDie();
        } while (white == black);
        CurrentTurn = (white > black ? Players[0] : Players[1]).UserId;
        BeginMoving([white, black]);
    }

    public void Roll(Guid userId)
    {
        RequireTurn(userId);
        if (Phase == BgPhase.Doubled) throw new InvalidMoveException("Wait for your opponent to answer the double.");
        if (Phase != BgPhase.Rolling) throw new InvalidMoveException("You already rolled.");
        int a = _rollDie(), b = _rollDie();
        BeginMoving(a == b ? [a, a, a, a] : [a, b]);
    }

    /// <summary>Before rolling, offer to play this game for twice the stakes.</summary>
    public void OfferDouble(Guid userId)
    {
        RequireTurn(userId);
        if (Phase != BgPhase.Rolling) throw new InvalidMoveException("You can only double before you roll.");
        if (CubeOwner is { } owner && owner != userId) throw new InvalidMoveException("Your opponent owns the cube.");
        if (CubeValue >= MaxCube) throw new InvalidMoveException("The cube is already at its maximum.");
        Phase = BgPhase.Doubled;
        Arm();
    }

    /// <summary>Accept: the stakes double and the cube becomes yours. Decline: you lose this game at the current stakes.</summary>
    public void RespondToDouble(Guid userId, bool accept)
    {
        if (IsGameOver) throw new InvalidMoveException("This game is over.");
        if (Phase != BgPhase.Doubled) throw new InvalidMoveException("There is no double to answer.");
        if (Find(userId) is null || userId == CurrentTurn) throw new InvalidMoveException("Only your opponent can answer the double.");
        if (accept)
        {
            CubeValue *= 2;
            CubeOwner = userId;
            Phase = BgPhase.Rolling;
            Arm();
        }
        else
        {
            Win(Current, forfeit: false, declined: true);
        }
    }

    private void BeginMoving(int[] dice)
    {
        Dice = dice;
        Remaining.Clear();
        Remaining.AddRange(dice);
        Phase = BgPhase.Moving;
        TurnNumber++;
        _turnStart = Board.Clone();
        _turnMoves.Clear();
        Arm();
    }

    /// <summary>Starts the clock for the next decision.</summary>
    private void Arm() => Deadline = _turnLimit is { } limit ? _clock() + limit : null;

    public bool IsOverdue(DateTimeOffset now) => !IsGameOver && Deadline is { } d && now >= d;

    /// <summary>Moves one checker from <paramref name="from"/> using <paramref name="die"/>. Returns true if it hit.</summary>
    public bool Move(Guid userId, int from, int die)
    {
        RequireTurn(userId);
        if (Phase != BgPhase.Moving) throw new InvalidMoveException("Roll the dice first.");
        var step = LegalSteps().FirstOrDefault(s => s.From == from && s.Die == die)
            ?? throw new InvalidMoveException("That move is not allowed.");

        var hit = Board.Apply(Current.Color, step);
        Remaining.Remove(die);
        _turnMoves.Add((step, hit));

        if (Board.OffCount(Current.Color) == BackgammonBoard.CheckersPerPlayer) Win(Current, forfeit: false, declined: false);
        return hit;
    }

    public void Undo(Guid userId)
    {
        RequireTurn(userId);
        if (Phase != BgPhase.Moving || _turnMoves.Count == 0) throw new InvalidMoveException("There is nothing to undo.");
        Board = _turnStart.Clone();
        Remaining.Clear();
        Remaining.AddRange(Dice);
        _turnMoves.Clear();
    }

    public bool CanUndo => Phase == BgPhase.Moving && _turnMoves.Count > 0;

    public void EndTurn(Guid userId)
    {
        RequireTurn(userId);
        if (Phase != BgPhase.Moving) throw new InvalidMoveException("Roll the dice first.");
        if (LegalSteps().Count > 0) throw new InvalidMoveException("You still have moves to play.");
        LastTurn = (CurrentTurn, _turnMoves.Count == 0 ? "no move" : BackgammonBoard.Notation(Current.Color, _turnMoves));
        CurrentTurn = Opponent(CurrentTurn).UserId;
        Phase = BgPhase.Rolling;
        Dice = [];
        Remaining.Clear();
        _turnMoves.Clear();
        Arm();
    }

    /// <summary>The player left: the opponent wins this game (a single game at the current stakes).</summary>
    public void Forfeit(Guid leavingUserId)
    {
        if (IsGameOver || Find(leavingUserId) is null) return;
        Win(Opponent(leavingUserId), forfeit: true, declined: false);
    }

    private void Win(BackgammonPlayer winner, bool forfeit, bool declined)
    {
        Result = forfeit || declined ? BgResult.Single : ResultFor(Board, winner.Color);
        WinnerId = winner.UserId;
        Points = (int)Result * CubeValue;
        winner.Score += Points;
        Forfeited = forfeit;
        Declined = declined;
        Deadline = null;
        if (_turnMoves.Count > 0) LastTurn = (CurrentTurn, BackgammonBoard.Notation(Current.Color, _turnMoves));
        Phase = BgPhase.GameOver;
        Dice = [];
        Remaining.Clear();
    }

    /// <summary>Single (1), gammon (2: loser bore off nothing) or backgammon (3: also a checker on the bar or in the winner's home).</summary>
    public static BgResult ResultFor(BackgammonBoard board, BgColor winner)
    {
        var loser = BackgammonBoard.Other(winner);
        if (board.OffCount(loser) > 0) return BgResult.Single;
        if (board.BarCount(loser) > 0) return BgResult.Backgammon;
        for (int i = 0; i < BackgammonBoard.Points; i++)
            if (board.Count(loser, i) > 0 && BackgammonBoard.IsHomeIndex(winner, i)) return BgResult.Backgammon;
        return BgResult.Gammon;
    }

    private void RequireTurn(Guid userId)
    {
        if (IsGameOver) throw new InvalidMoveException("This game is over.");
        if (Find(userId) is null) throw new InvalidMoveException("You are not playing in this match.");
        if (CurrentTurn != userId) throw new InvalidMoveException("It is not your turn.");
    }
}
