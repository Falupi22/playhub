using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace PlayHub.PlayTest;

public enum Outcome { Pass, Fail, Skip }

public sealed record Check(DateTimeOffset At, int Cycle, string Area, string Name, Outcome Outcome, string Detail, double Seconds);

/// <summary>Collects every check, delivery delays and AI usage, and writes the Markdown report.</summary>
public sealed class Report(Options options)
{
    private readonly ConcurrentQueue<Check> _checks = new();
    private readonly ConcurrentDictionary<string, ConcurrentBag<double>> _delays = new();
    public int Cycle;

    public void Add(string area, string name, Outcome outcome, string detail = "", double seconds = 0)
    {
        var c = new Check(DateTimeOffset.Now, Cycle, area, name, outcome, detail, seconds);
        _checks.Enqueue(c);
        var mark = outcome switch { Outcome.Pass => "PASS", Outcome.Fail => "FAIL", _ => "SKIP" };
        Console.ForegroundColor = outcome switch { Outcome.Pass => ConsoleColor.Green, Outcome.Fail => ConsoleColor.Red, _ => ConsoleColor.DarkYellow };
        Console.Write($"[{c.At:HH:mm:ss}] {mark} ");
        Console.ResetColor();
        Console.WriteLine($"{area} · {name}{(detail.Length > 0 ? " — " + detail : "")}{(seconds > 0 ? $" ({seconds:0.0}s)" : "")}");
    }

    /// <summary>Runs one step; any exception becomes a failed check (the run goes on).</summary>
    public async Task<bool> Step(string area, string name, Func<Task<string?>> body)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var detail = await body();
            Add(area, name, Outcome.Pass, detail ?? "", sw.Elapsed.TotalSeconds);
            return true;
        }
        catch (SkipException skip)
        {
            Add(area, name, Outcome.Skip, skip.Message, sw.Elapsed.TotalSeconds);
            return false;
        }
        catch (Exception ex)
        {
            Add(area, name, Outcome.Fail, ex is PlayTestException or TimeoutException or Microsoft.AspNetCore.SignalR.HubException ? ex.Message : ex.ToString(), sw.Elapsed.TotalSeconds);
            return false;
        }
    }

    public void Delay(string kind, double ms) => _delays.GetOrAdd(kind, _ => []).Add(ms);

    public int Count(Outcome o) => _checks.Count(c => c.Outcome == o);

    public string Write(string path, AiBudget ai, TimeSpan elapsed)
    {
        var all = _checks.ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"# PlayHub play-test report");
        sb.AppendLine();
        sb.AppendLine($"- **Target:** {options.Url}");
        sb.AppendLine($"- **When:** {DateTimeOffset.Now:yyyy-MM-dd HH:mm} (ran {elapsed.ToString(@"h\:mm\:ss")},{Cycle} cycle(s), {options.Players} players)");
        sb.AppendLine($"- **Result:** {Count(Outcome.Pass)} passed, {Count(Outcome.Fail)} failed, {Count(Outcome.Skip)} skipped");
        sb.AppendLine($"- **AI actions:** {ai.Used} of {ai.Limit} allowed ({string.Join(", ", ai.ByKind.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"))}){(ai.Refused > 0 ? $"; {ai.Refused} skipped to stay under the limit" : "")}");
        sb.AppendLine();
        if (!_delays.IsEmpty)
        {
            sb.AppendLine("## Delivery delays (send → other players receive)");
            sb.AppendLine();
            sb.AppendLine("| What | Count | Median | 95th percentile | Max |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var (kind, bag) in _delays.OrderBy(k => k.Key))
            {
                var v = bag.OrderBy(x => x).ToArray();
                sb.AppendLine($"| {kind} | {v.Length} | {v[v.Length / 2]:0} ms | {v[Math.Min(v.Length - 1, (int)(v.Length * 0.95))]:0} ms | {v[^1]:0} ms |");
            }
            sb.AppendLine();
        }
        var failures = all.Where(c => c.Outcome == Outcome.Fail).ToList();
        if (failures.Count > 0)
        {
            sb.AppendLine("## Failures");
            sb.AppendLine();
            foreach (var g in failures.GroupBy(f => (f.Area, f.Name)))
                sb.AppendLine($"- **{g.Key.Area} · {g.Key.Name}** ({g.Count()}×): {Esc(g.First().Detail)}");
            sb.AppendLine();
        }
        sb.AppendLine("## By area");
        sb.AppendLine();
        sb.AppendLine("| Area | Passed | Failed | Skipped |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var g in all.GroupBy(c => c.Area).OrderBy(g => g.Key))
            sb.AppendLine($"| {g.Key} | {g.Count(c => c.Outcome == Outcome.Pass)} | {g.Count(c => c.Outcome == Outcome.Fail)} | {g.Count(c => c.Outcome == Outcome.Skip)} |");
        sb.AppendLine();
        sb.AppendLine("## Every check");
        sb.AppendLine();
        sb.AppendLine("| Time | Cycle | Area | Check | Result | Detail |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var c in all)
            sb.AppendLine($"| {c.At:HH:mm:ss} | {c.Cycle} | {c.Area} | {Esc(c.Name)} | {c.Outcome} | {Esc(c.Detail)} |");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, sb.ToString());
        return Path.GetFullPath(path);
    }

    private static string Esc(string s) => Player.Trim(s.Replace("|", @"\|").Replace("\r", " ").Replace("\n", " "));
}

public sealed class SkipException(string message) : Exception(message);

/// <summary>
/// Caps how many actions may make the server call the AI model (bot replies, 20 Questions, Story Duel rounds, coach hints,
/// a custom Bingo theme), so a run against production costs a bounded, small amount. The server's own spending caps still apply.
/// </summary>
public sealed class AiBudget(int limit)
{
    private int _used;
    private int _refused;
    public int Limit { get; } = limit;
    public int Used => _used;
    public int Refused => _refused;
    public ConcurrentDictionary<string, int> ByKind { get; } = new();

    public bool TryUse(string kind, int calls = 1)
    {
        while (true)
        {
            var used = _used;
            if (used + calls > Limit) { Interlocked.Increment(ref _refused); return false; }
            if (Interlocked.CompareExchange(ref _used, used + calls, used) == used)
            {
                ByKind.AddOrUpdate(kind, calls, (_, n) => n + calls);
                return true;
            }
        }
    }

    /// <summary>Replaces a reservation with the number of calls that actually happened (never below zero).</summary>
    public void Settle(string kind, int reserved, int actual)
    {
        Interlocked.Add(ref _used, actual - reserved);
        ByKind.AddOrUpdate(kind, actual, (_, n) => n - reserved + actual);
    }

    public void Use(string kind, int calls = 1)
    {
        if (!TryUse(kind, calls)) throw new SkipException($"AI limit reached ({Used}/{Limit}): skipped to save API usage");
    }
}
