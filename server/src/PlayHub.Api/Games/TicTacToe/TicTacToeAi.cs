using PlayHub.Api.Games.Bots;

namespace PlayHub.Api.Games.TicTacToe;

/// <summary>
/// Tic Tac Toe bot. Classic 3×3 on Hard is solved with minimax (never loses). Larger boards use a threat score:
/// every window of K cells that is still winnable for a side adds weight that grows with the marks already in it.
/// It always takes a win and blocks an immediate loss (Easy sometimes misses a block).
/// </summary>
public static class TicTacToeAi
{
    private static readonly (int dr, int dc)[] Directions = [(0, 1), (1, 0), (1, 1), (1, -1)];

    public static (int Row, int Col) ChooseMove(TicTacToeBoard board, Mark me, BotDifficulty difficulty, Random rng)
    {
        var cells = board.Cells.ToArray();
        var size = board.Size;
        if (cells.All(c => c == Mark.None))
        {
            var center = size / 2;
            return difficulty == BotDifficulty.Easy && size > 3
                ? (center + rng.Next(-1, 2), center + rng.Next(-1, 2))
                : (center, center);
        }

        var opp = me == Mark.X ? Mark.O : Mark.X;

        if (size == 3 && board.Sequence == 3 && difficulty == BotDifficulty.Hard)
        {
            var best = BestMinimax(cells, me, opp);
            return (best / 3, best % 3);
        }

        var windows = Windows(size, board.Sequence);
        var candidates = Candidates(cells, size);

        // 1. Win now. 2. Block the opponent's win (Easy misses this 40% of the time).
        var win = candidates.FirstOrDefault(i => CompletesLine(cells, windows, i, me, board.Sequence), -1);
        if (win >= 0) return (win / size, win % size);
        var block = candidates.FirstOrDefault(i => CompletesLine(cells, windows, i, opp, board.Sequence), -1);
        if (block >= 0 && !(difficulty == BotDifficulty.Easy && rng.NextDouble() < 0.4)) return (block / size, block % size);

        var ranked = candidates
            .Select(i => (Index: i, Score: Score(cells, windows, i, me, opp, size)))
            .OrderByDescending(x => x.Score)
            .ToList();

        var pick = difficulty switch
        {
            BotDifficulty.Easy when rng.NextDouble() < 0.35 => ranked[rng.Next(ranked.Count)].Index,
            BotDifficulty.Easy => ranked[rng.Next(Math.Min(4, ranked.Count))].Index,
            BotDifficulty.Medium when rng.NextDouble() < 0.25 => ranked[rng.Next(Math.Min(2, ranked.Count))].Index,
            _ => ranked[0].Index,
        };
        return (pick / size, pick % size);
    }

    /// <summary>Empty cells next to existing marks (within 2), or every empty cell on small boards.</summary>
    private static List<int> Candidates(Mark[] cells, int size)
    {
        var list = new List<int>();
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] != Mark.None) continue;
            if (size <= 5) { list.Add(i); continue; }
            int r = i / size, c = i % size;
            var near = false;
            for (int dr = -2; dr <= 2 && !near; dr++)
                for (int dc = -2; dc <= 2 && !near; dc++)
                {
                    int rr = r + dr, cc = c + dc;
                    near = rr >= 0 && cc >= 0 && rr < size && cc < size && cells[rr * size + cc] != Mark.None;
                }
            if (near) list.Add(i);
        }
        return list;
    }

    /// <summary>All lines of K cells, indexed by the cells they contain.</summary>
    private static List<int[]>[] Windows(int size, int k)
    {
        var byCell = new List<int[]>[size * size];
        for (int i = 0; i < byCell.Length; i++) byCell[i] = [];
        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++)
                foreach (var (dr, dc) in Directions)
                {
                    int endR = r + dr * (k - 1), endC = c + dc * (k - 1);
                    if (endR < 0 || endR >= size || endC < 0 || endC >= size) continue;
                    var window = new int[k];
                    for (int j = 0; j < k; j++) window[j] = (r + dr * j) * size + c + dc * j;
                    foreach (var cell in window) byCell[cell].Add(window);
                }
        return byCell;
    }

    private static bool CompletesLine(Mark[] cells, List<int[]>[] windows, int index, Mark mark, int k) =>
        windows[index].Any(w => w.Count(i => cells[i] == mark) == k - 1 && w.All(i => cells[i] == mark || cells[i] == Mark.None));

    private static double Score(Mark[] cells, List<int[]>[] windows, int index, Mark me, Mark opp, int size)
    {
        double attack = 0, defend = 0;
        foreach (var w in windows[index])
        {
            int mine = 0, theirs = 0;
            foreach (var i in w)
            {
                if (cells[i] == me) mine++;
                else if (cells[i] == opp) theirs++;
            }
            if (theirs == 0) attack += Math.Pow(8, mine);
            if (mine == 0) defend += Math.Pow(8, theirs);
        }
        int r = index / size, c = index % size;
        double centre = -(Math.Abs(r - (size - 1) / 2.0) + Math.Abs(c - (size - 1) / 2.0)) * 0.01;
        return attack * 1.1 + defend + centre;
    }

    private static int BestMinimax(Mark[] cells, Mark me, Mark opp)
    {
        int bestScore = int.MinValue, bestMove = -1;
        for (int i = 0; i < 9; i++)
        {
            if (cells[i] != Mark.None) continue;
            cells[i] = me;
            var score = Minimax(cells, opp, me, opp, 1);
            cells[i] = Mark.None;
            if (score > bestScore) (bestScore, bestMove) = (score, i);
        }
        return bestMove;
    }

    private static int Minimax(Mark[] cells, Mark toMove, Mark me, Mark opp, int depth)
    {
        var winner = Winner3(cells);
        if (winner == me) return 10 - depth;
        if (winner == opp) return depth - 10;
        if (cells.All(c => c != Mark.None)) return 0;

        var maximizing = toMove == me;
        var best = maximizing ? int.MinValue : int.MaxValue;
        for (int i = 0; i < 9; i++)
        {
            if (cells[i] != Mark.None) continue;
            cells[i] = toMove;
            var score = Minimax(cells, toMove == me ? opp : me, me, opp, depth + 1);
            cells[i] = Mark.None;
            best = maximizing ? Math.Max(best, score) : Math.Min(best, score);
        }
        return best;
    }

    private static readonly int[][] Lines3 = [[0, 1, 2], [3, 4, 5], [6, 7, 8], [0, 3, 6], [1, 4, 7], [2, 5, 8], [0, 4, 8], [2, 4, 6]];

    private static Mark Winner3(Mark[] c)
    {
        foreach (var l in Lines3)
            if (c[l[0]] != Mark.None && c[l[0]] == c[l[1]] && c[l[1]] == c[l[2]]) return c[l[0]];
        return Mark.None;
    }
}
