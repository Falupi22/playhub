using System.Text;

namespace PlayHub.Api.Games.Backgammon;

public enum BgColor
{
    /// <summary>Moves from point 24 down to point 1 (array index 23 → 0) and bears off below index 0.</summary>
    White = 0,
    /// <summary>Moves from index 0 up to index 23 and bears off above index 23.</summary>
    Black = 1,
}

/// <summary>One checker step. <see cref="From"/> may be <see cref="BackgammonBoard.Bar"/>; <see cref="To"/> may be <see cref="BackgammonBoard.Off"/>.</summary>
public sealed record BgMove(int From, int To, int Die);

/// <summary>
/// Backgammon position. Points are stored by absolute index 0..23 (White's point n is index n-1):
/// positive values are White checkers, negative values Black checkers.
/// </summary>
public sealed class BackgammonBoard
{
    public const int Points = 24;
    public const int CheckersPerPlayer = 15;
    public const int Bar = 24;
    public const int Off = 25;

    private readonly int[] _points = new int[Points];
    private readonly int[] _bar = new int[2];
    private readonly int[] _off = new int[2];

    public static BackgammonBoard Initial()
    {
        var b = new BackgammonBoard();
        // White: 2 on its 24-point, 5 on 13, 3 on 8, 5 on 6. Black mirrors it.
        foreach (var (index, count) in new[] { (23, 2), (12, 5), (7, 3), (5, 5) })
        {
            b._points[index] = count;
            b._points[Points - 1 - index] = -count;
        }
        return b;
    }

    /// <summary>Builds a position for tests: white/black map absolute index → checker count.</summary>
    public static BackgammonBoard FromLayout(IDictionary<int, int> white, IDictionary<int, int> black, int whiteBar = 0, int blackBar = 0)
    {
        var b = new BackgammonBoard();
        foreach (var (i, n) in white) b._points[i] += n;
        foreach (var (i, n) in black)
        {
            if (b._points[i] > 0) throw new ArgumentException($"Point {i} has both colors.");
            b._points[i] -= n;
        }
        b._bar[0] = whiteBar;
        b._bar[1] = blackBar;
        b._off[0] = CheckersPerPlayer - white.Values.Sum() - whiteBar;
        b._off[1] = CheckersPerPlayer - black.Values.Sum() - blackBar;
        if (b._off[0] < 0 || b._off[1] < 0) throw new ArgumentException("Too many checkers.");
        return b;
    }

    public BackgammonBoard Clone()
    {
        var b = new BackgammonBoard();
        Array.Copy(_points, b._points, Points);
        Array.Copy(_bar, b._bar, 2);
        Array.Copy(_off, b._off, 2);
        return b;
    }

    public IReadOnlyList<int> PointValues => _points;
    public int BarCount(BgColor c) => _bar[(int)c];
    public int OffCount(BgColor c) => _off[(int)c];

    public static BgColor Other(BgColor c) => c == BgColor.White ? BgColor.Black : BgColor.White;
    public static int Direction(BgColor c) => c == BgColor.White ? -1 : 1;

    /// <summary>The point number (1..24) as that player counts it; also its distance to bearing off.</summary>
    public static int PipOf(BgColor c, int index) => c == BgColor.White ? index + 1 : Points - index;

    public static int EntryIndex(BgColor c, int die) => c == BgColor.White ? Points - die : die - 1;

    public static bool IsHomeIndex(BgColor c, int index) => PipOf(c, index) <= 6;

    public int Count(BgColor c, int index)
    {
        var v = _points[index];
        return c == BgColor.White ? Math.Max(0, v) : Math.Max(0, -v);
    }

    public bool AllHome(BgColor c)
    {
        if (_bar[(int)c] > 0) return false;
        for (int i = 0; i < Points; i++)
            if (Count(c, i) > 0 && !IsHomeIndex(c, i)) return false;
        return true;
    }

    public int PipCount(BgColor c)
    {
        var total = _bar[(int)c] * 25;
        for (int i = 0; i < Points; i++) total += Count(c, i) * PipOf(c, i);
        return total;
    }

    /// <summary>Where a checker of color <paramref name="c"/> at <paramref name="from"/> lands with <paramref name="die"/>, if allowed.</summary>
    public bool TryTarget(BgColor c, int from, int die, out int to)
    {
        to = -1;
        var opp = Other(c);
        if (from == Bar)
        {
            if (_bar[(int)c] == 0) return false;
            to = EntryIndex(c, die);
            return Count(opp, to) < 2;
        }
        if (_bar[(int)c] > 0 || from is < 0 or >= Points || Count(c, from) == 0) return false;

        var target = from + Direction(c) * die;
        if (target is >= 0 and < Points)
        {
            to = target;
            return Count(opp, target) < 2;
        }

        // Bearing off: all checkers must be home. A larger die may bear off only from the farthest point.
        if (!AllHome(c)) return false;
        var pip = PipOf(c, from);
        if (die == pip || (die > pip && !HasCheckerFartherThan(c, pip)))
        {
            to = Off;
            return true;
        }
        return false;
    }

    private bool HasCheckerFartherThan(BgColor c, int pip)
    {
        for (int i = 0; i < Points; i++)
            if (Count(c, i) > 0 && PipOf(c, i) > pip) return true;
        return false;
    }

    /// <summary>All single steps for one die value.</summary>
    public IEnumerable<BgMove> StepsFor(BgColor c, int die)
    {
        if (_bar[(int)c] > 0)
        {
            if (TryTarget(c, Bar, die, out var entry)) yield return new BgMove(Bar, entry, die);
            yield break;
        }
        for (int i = 0; i < Points; i++)
            if (Count(c, i) > 0 && TryTarget(c, i, die, out var to)) yield return new BgMove(i, to, die);
    }

    /// <summary>Applies a step that is known to be legal. Returns true if it hit an opponent blot.</summary>
    public bool Apply(BgColor c, BgMove move)
    {
        var sign = c == BgColor.White ? 1 : -1;
        if (move.From == Bar) _bar[(int)c]--;
        else _points[move.From] -= sign;

        if (move.To == Off)
        {
            _off[(int)c]++;
            return false;
        }

        var hit = Count(Other(c), move.To) == 1;
        if (hit)
        {
            _points[move.To] = 0;
            _bar[(int)Other(c)]++;
        }
        _points[move.To] += sign;
        return hit;
    }

    public string Key()
    {
        var sb = new StringBuilder(80);
        foreach (var v in _points) sb.Append(v).Append(',');
        sb.Append(_bar[0]).Append(',').Append(_bar[1]).Append(',').Append(_off[0]).Append(',').Append(_off[1]);
        return sb.ToString();
    }

    /// <summary>Standard notation from the mover's point of view, e.g. "13/7 8/7*" or "bar/22 6/off".</summary>
    public static string Notation(BgColor c, IEnumerable<(BgMove Move, bool Hit)> steps) =>
        string.Join(' ', steps.Select(s =>
            $"{(s.Move.From == Bar ? "bar" : PipOf(c, s.Move.From).ToString())}/{(s.Move.To == Off ? "off" : PipOf(c, s.Move.To).ToString())}{(s.Hit ? "*" : "")}"));
}

/// <summary>Legal-move rules: a player must use as many dice as possible, and the larger die if only one can be used.</summary>
public static class BackgammonRules
{
    /// <summary>The steps the player may take now, given the dice still to be played.</summary>
    public static IReadOnlyList<BgMove> LegalSteps(BackgammonBoard board, BgColor c, IReadOnlyList<int> dice)
    {
        if (dice.Count == 0) return [];
        var memo = new Dictionary<string, int>();
        var max = MaxPlayable(board, c, dice, memo);
        if (max == 0) return [];

        var steps = new List<BgMove>();
        foreach (var die in dice.Distinct())
        {
            foreach (var step in board.StepsFor(c, die))
            {
                var next = board.Clone();
                next.Apply(c, step);
                if (1 + MaxPlayable(next, c, Without(dice, die), memo) == max) steps.Add(step);
            }
        }

        if (max == 1 && dice.Count == 2 && dice[0] != dice[1])
        {
            var high = Math.Max(dice[0], dice[1]);
            if (steps.Any(s => s.Die == high)) steps.RemoveAll(s => s.Die != high);
        }
        return steps;
    }

    /// <summary>Every distinct end position reachable with a legal full play, with one move sequence for each.</summary>
    public static List<(List<BgMove> Moves, BackgammonBoard Result, int Hits)> Plays(BackgammonBoard board, BgColor c, IReadOnlyList<int> dice)
    {
        var results = new Dictionary<string, (List<BgMove>, BackgammonBoard, int)>();
        var visited = new HashSet<string>();
        Walk(board, dice, [], 0);
        return results.Values.ToList();

        void Walk(BackgammonBoard current, IReadOnlyList<int> remaining, List<BgMove> path, int hits)
        {
            if (!visited.Add(current.Key() + "|" + string.Join(',', remaining.Order()))) return;
            var steps = LegalSteps(current, c, remaining);
            if (steps.Count == 0)
            {
                results.TryAdd(current.Key(), (path, current, hits));
                return;
            }
            foreach (var step in steps)
            {
                var next = current.Clone();
                var hit = next.Apply(c, step);
                Walk(next, Without(remaining, step.Die), [.. path, step], hits + (hit ? 1 : 0));
            }
        }
    }

    private static int MaxPlayable(BackgammonBoard board, BgColor c, IReadOnlyList<int> dice, Dictionary<string, int> memo)
    {
        if (dice.Count == 0) return 0;
        var key = board.Key() + "|" + string.Join(',', dice.Order());
        if (memo.TryGetValue(key, out var cached)) return cached;

        var best = 0;
        foreach (var die in dice.Distinct())
        {
            foreach (var step in board.StepsFor(c, die))
            {
                var next = board.Clone();
                next.Apply(c, step);
                best = Math.Max(best, 1 + MaxPlayable(next, c, Without(dice, die), memo));
                if (best == dice.Count) break;
            }
            if (best == dice.Count) break;
        }
        memo[key] = best;
        return best;
    }

    public static List<int> Without(IReadOnlyList<int> dice, int die)
    {
        var list = dice.ToList();
        list.Remove(die);
        return list;
    }
}
