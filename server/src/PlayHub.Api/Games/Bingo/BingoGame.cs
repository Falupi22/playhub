namespace PlayHub.Api.Games.Bingo;

public enum BingoWinMode
{
    /// <summary>Any full row, column or diagonal (the original "3 in a row").</summary>
    Line,
    /// <summary>Every cell on the card.</summary>
    FullCard,
}

public sealed record BingoSettings(int CardSize = 3, BingoWinMode WinMode = BingoWinMode.Line, int DrawIntervalSeconds = 6, string Theme = "Animals")
{
    public const int MinCardSize = 3;
    public const int MaxCardSize = 5;
    public const int MinInterval = 2;
    public const int MaxInterval = 20;
    public const int MaxThemeLength = 40;

    public int CellCount => CardSize * CardSize;

    public BingoSettings Validate() => this with
    {
        CardSize = Math.Clamp(CardSize, MinCardSize, MaxCardSize),
        DrawIntervalSeconds = Math.Clamp(DrawIntervalSeconds, MinInterval, MaxInterval),
        WinMode = Enum.IsDefined(WinMode) ? WinMode : BingoWinMode.Line,
        Theme = string.IsNullOrWhiteSpace(Theme) ? "Animals" : Theme.Trim()[..Math.Min(Theme.Trim().Length, MaxThemeLength)],
    };
}

public static class BingoRules
{
    public static bool HasBingo(IReadOnlyList<bool> marked, int size, BingoWinMode mode)
    {
        if (mode == BingoWinMode.FullCard) return marked.All(m => m);

        for (int i = 0; i < size; i++)
        {
            bool row = true, col = true;
            for (int j = 0; j < size; j++)
            {
                row &= marked[i * size + j];
                col &= marked[j * size + i];
            }
            if (row || col) return true;
        }
        bool diag = true, anti = true;
        for (int i = 0; i < size; i++)
        {
            diag &= marked[i * size + i];
            anti &= marked[i * size + (size - 1 - i)];
        }
        return diag || anti;
    }
}

public sealed class BingoPlayer
{
    public required Guid UserId { get; init; }
    public required string Name { get; init; }
    public required string[] Card { get; init; }
    public required bool[] Marked { get; init; }
    public int? Placement { get; set; }
    public bool Left { get; set; }
}

public sealed record BingoStanding(Guid UserId, string Name, int Placement, bool IsWinner, int Matched, bool Left);

public enum ClaimOutcome
{
    Accepted,
    NotABingo,
    AlreadyWon,
    GameOver,
    NotPlaying,
}

/// <summary>
/// Server-authoritative Bingo game. The server draws words; players mark called words on their own card
/// and claim Bingo. Claims are verified on the server, so a client cannot cheat.
/// </summary>
public sealed class BingoGame
{
    public const int PodiumSize = 3;

    private readonly List<string> _drawOrder;
    private readonly HashSet<string> _drawn = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _drawnList = [];
    private readonly List<Guid> _winners = [];

    public BingoGame(BingoSettings settings, IReadOnlyList<string> pool, IEnumerable<(Guid id, string name)> players, Random rng)
    {
        Settings = settings.Validate();
        var words = pool.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count < Settings.CellCount)
            throw new ArgumentException($"Need at least {Settings.CellCount} distinct words, got {words.Count}.", nameof(pool));

        foreach (var (id, name) in players)
        {
            var card = words.OrderBy(_ => rng.Next()).Take(Settings.CellCount).ToArray();
            Players[id] = new BingoPlayer { UserId = id, Name = name, Card = card, Marked = new bool[card.Length] };
        }
        if (Players.Count < 2) throw new ArgumentException("Bingo needs at least 2 players.", nameof(players));

        _drawOrder = words.OrderBy(_ => rng.Next()).ToList();
        TargetWinners = Math.Min(PodiumSize, Players.Count - 1);
        StartedAt = DateTimeOffset.UtcNow;
    }

    public BingoSettings Settings { get; }
    public Dictionary<Guid, BingoPlayer> Players { get; } = [];
    public int TargetWinners { get; }
    public DateTimeOffset StartedAt { get; }
    public IReadOnlyList<string> Drawn => _drawnList;
    public string? LastWord => _drawnList.Count > 0 ? _drawnList[^1] : null;
    public int TotalWords => _drawOrder.Count;
    public IReadOnlyList<Guid> Winners => _winners;
    public bool IsCalled(string word) => _drawn.Contains(word);
    public bool IsOver { get; private set; }

    /// <summary>Draws the next word. Returns null (and ends the game) when the pool is exhausted.</summary>
    public string? Draw()
    {
        if (IsOver) return null;
        if (_drawnList.Count >= _drawOrder.Count)
        {
            IsOver = true;
            return null;
        }
        var word = _drawOrder[_drawnList.Count];
        _drawnList.Add(word);
        _drawn.Add(word);
        return word;
    }

    /// <summary>Toggles a mark. Only called words can be marked; unmarking is always allowed.</summary>
    public bool ToggleMark(Guid userId, int index)
    {
        if (IsOver || !Players.TryGetValue(userId, out var p) || p.Left || p.Placement is not null) return false;
        if (index < 0 || index >= p.Card.Length) return false;
        if (p.Marked[index])
        {
            p.Marked[index] = false;
            return true;
        }
        if (!_drawn.Contains(p.Card[index])) return false;
        p.Marked[index] = true;
        return true;
    }

    public ClaimOutcome Claim(Guid userId)
    {
        if (IsOver) return ClaimOutcome.GameOver;
        if (!Players.TryGetValue(userId, out var p) || p.Left) return ClaimOutcome.NotPlaying;
        if (p.Placement is not null) return ClaimOutcome.AlreadyWon;
        if (!BingoRules.HasBingo(p.Marked, Settings.CardSize, Settings.WinMode)) return ClaimOutcome.NotABingo;

        _winners.Add(userId);
        p.Placement = _winners.Count;
        EvaluateEnd();
        return ClaimOutcome.Accepted;
    }

    public void PlayerLeft(Guid userId)
    {
        if (!Players.TryGetValue(userId, out var p)) return;
        p.Left = true;
        EvaluateEnd();
    }

    public void ForceEnd() => IsOver = true;

    private void EvaluateEnd()
    {
        var activeNonWinners = Players.Values.Count(p => !p.Left && p.Placement is null);
        if (_winners.Count >= TargetWinners || activeNonWinners <= 1) IsOver = true;
    }

    /// <summary>Cells on the card whose word has been called (used to rank non-winners).</summary>
    public int Matched(BingoPlayer p) => p.Card.Count(_drawn.Contains);

    /// <summary>Full list: winners in claim order, then everyone else by matched cells (ties share a place).</summary>
    public IReadOnlyList<BingoStanding> Standings()
    {
        var result = new List<BingoStanding>();
        foreach (var id in _winners)
        {
            var p = Players[id];
            result.Add(new BingoStanding(p.UserId, p.Name, p.Placement!.Value, true, Matched(p), p.Left));
        }

        var rest = Players.Values
            .Where(p => p.Placement is null)
            .OrderBy(p => p.Left)
            .ThenByDescending(Matched)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int place = _winners.Count;
        (bool left, int matched)? previous = null;
        for (int i = 0; i < rest.Count; i++)
        {
            var key = (rest[i].Left, Matched(rest[i]));
            if (previous != key) place = _winners.Count + i + 1;
            previous = key;
            result.Add(new BingoStanding(rest[i].UserId, rest[i].Name, place, false, key.Item2, rest[i].Left));
        }
        return result;
    }
}
