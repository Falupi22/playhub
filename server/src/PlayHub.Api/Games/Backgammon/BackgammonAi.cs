using PlayHub.Api.Games.Bots;

namespace PlayHub.Api.Games.Backgammon;

public sealed record BgPlay(IReadOnlyList<BgMove> Moves, BackgammonBoard Result, int Hits, double Score);

/// <summary>
/// Backgammon bot: tries every legal play and scores the resulting position with simple, well-known ideas
/// (race lead, made points, primes, safe checkers, hitting, bearing off). No training needed.
/// </summary>
public static class BackgammonAi
{
    public static List<BgPlay> RankPlays(BackgammonBoard board, BgColor me, IReadOnlyList<int> dice) =>
        BackgammonRules.Plays(board, me, dice)
            .Select(p => new BgPlay(p.Moves, p.Result, p.Hits, Evaluate(p.Result, me)))
            .OrderByDescending(p => p.Score)
            .ToList();

    public static BgPlay? Choose(BackgammonBoard board, BgColor me, IReadOnlyList<int> dice, BotDifficulty difficulty, Random rng)
    {
        var ranked = RankPlays(board, me, dice);
        if (ranked.Count == 0) return null;
        var index = difficulty switch
        {
            BotDifficulty.Easy => rng.NextDouble() < 0.4 ? rng.Next(Math.Max(1, ranked.Count / 2)) : rng.Next(Math.Min(3, ranked.Count)),
            BotDifficulty.Medium => rng.NextDouble() < 0.7 ? 0 : rng.Next(Math.Min(3, ranked.Count)),
            _ => 0,
        };
        return ranked[index];
    }

    /// <summary>
    /// A rough 0..1 chance that <paramref name="me"/> wins: my position score minus the opponent's, squashed.
    /// Scaled so a 12-pip lead in a pure race is about 73% (a classic double and take).
    /// </summary>
    public static double WinChance(BackgammonBoard b, BgColor me)
    {
        var edge = Evaluate(b, me) - Evaluate(b, BackgammonBoard.Other(me));
        return 1 / (1 + Math.Exp(-edge / 24));
    }

    /// <summary>Offer a double when clearly ahead (the usual doubling window is about 70% to win).</summary>
    public static bool ShouldDouble(BackgammonBoard b, BgColor me, BotDifficulty difficulty, Random rng)
    {
        var p = WinChance(b, me);
        return difficulty switch
        {
            BotDifficulty.Easy => p >= 0.8 && rng.NextDouble() < 0.5,
            BotDifficulty.Medium => p >= 0.7 + (rng.NextDouble() - 0.5) * 0.1,
            _ => p is >= 0.7 and < 0.93,   // when far ahead, keep playing for a gammon instead
        };
    }

    /// <summary>Accept a double when the chance to win is above the classic take point (25%).</summary>
    public static bool ShouldTake(BackgammonBoard b, BgColor me, BotDifficulty difficulty, Random rng)
    {
        var p = WinChance(b, me);
        return difficulty switch
        {
            BotDifficulty.Easy => p >= 0.12 || rng.NextDouble() < 0.3,
            BotDifficulty.Medium => p >= 0.2,
            _ => p >= 0.25,
        };
    }

    public static double Evaluate(BackgammonBoard b, BgColor me)
    {
        var opp = BackgammonBoard.Other(me);
        double score = (b.PipCount(opp) - b.PipCount(me)) * 0.5;
        score += b.OffCount(me) * 4 - b.OffCount(opp) * 4;
        score += b.BarCount(opp) * 9 - b.BarCount(me) * 9;

        var contact = HasContact(b);
        int prime = 0;
        for (int i = 0; i < BackgammonBoard.Points; i++)
        {
            // Walk in my direction of travel so primes are counted along my path.
            var idx = me == BgColor.White ? BackgammonBoard.Points - 1 - i : i;
            var n = b.Count(me, idx);
            var pip = BackgammonBoard.PipOf(me, idx);

            if (n >= 2)
            {
                if (contact)
                {
                    score += 2.5;
                    if (pip <= 6) score += 3;            // home-board point: blocks and makes hits stick
                    else if (pip == 7) score += 2;       // the "bar point"
                    else if (pip >= 19) score += 1.5;    // anchor in the opponent's home board
                }
                prime++;
                if (contact && prime >= 2) score += prime * 1.5;
                if (n > 5) score -= (n - 5) * 0.8;       // over-stacked
            }
            else
            {
                prime = 0;
                if (n == 1 && contact) score -= BlotRisk(b, me, idx) * (25 - pip) / 25.0 * 6;
            }
        }

        if (!contact) score += (b.PipCount(opp) - b.PipCount(me)) * 0.5; // pure race: pips matter more
        return score;
    }

    /// <summary>0..1-ish chance-like weight that the opponent hits a blot at <paramref name="index"/>.</summary>
    private static double BlotRisk(BackgammonBoard b, BgColor me, int index)
    {
        var opp = BackgammonBoard.Other(me);
        double risk = 0;
        // Opponent checkers that move toward this point from behind it (or enter from the bar).
        for (int j = 0; j < BackgammonBoard.Points; j++)
        {
            if (b.Count(opp, j) == 0) continue;
            var distance = (index - j) * BackgammonBoard.Direction(opp);
            if (distance is >= 1 and <= 6) risk += 0.35;
            else if (distance is >= 7 and <= 12) risk += 0.12;
        }
        // Checkers entering from the bar land in my home board.
        if (b.BarCount(opp) > 0 && BackgammonBoard.IsHomeIndex(me, index)) risk += 0.35;
        return Math.Min(risk, 1);
    }

    /// <summary>False once the two armies have passed each other (a pure race).</summary>
    public static bool HasContact(BackgammonBoard b)
    {
        if (b.BarCount(BgColor.White) > 0 || b.BarCount(BgColor.Black) > 0) return true;
        int maxWhite = -1, minBlack = BackgammonBoard.Points;
        for (int i = 0; i < BackgammonBoard.Points; i++)
        {
            if (b.Count(BgColor.White, i) > 0) maxWhite = Math.Max(maxWhite, i);
            if (b.Count(BgColor.Black, i) > 0) minBlack = Math.Min(minBlack, i);
        }
        return minBlack < maxWhite;
    }
}
