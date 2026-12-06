namespace PlayHub.PlayTest;

public sealed class Options
{
    public required Uri Url { get; init; }
    public int Players { get; init; } = 7;
    public double Minutes { get; init; }
    public int Cycles { get; init; } = 1;
    public int AiCalls { get; init; } = 10;
    public string Prefix { get; init; } = "pt";
    public string AccountsFile { get; init; } = "playtest-accounts.json";
    public string ReportFile { get; init; } = Path.Combine("reports", $"playtest-{DateTime.Now:yyyyMMdd-HHmm}.md");
    public bool Cleanup { get; init; }
    public bool Yes { get; init; }

    public bool IsLocal => Url.IsLoopback || Url.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || Url.Host.EndsWith(".test", StringComparison.OrdinalIgnoreCase);

    public const string Usage = """
        PlayHub play-test: simulated players sign up, befriend each other, chat, party up and play every game
        together and against bots, then write a report.

          dotnet run -- --url <site> [options]

          --url <site>         e.g. http://localhost:5317 or https://playhub-tf.up.railway.app
          --players <2-7>      simulated players (default 7)
          --cycles <n>         how many rounds of the whole scenario (default 1)
          --minutes <m>        keep repeating cycles for this long (overrides --cycles)
          --ai-calls <n>       most AI model calls the run may cause, bots' own comments included (default 10;
                               0 = no AI at all: the AI games, bot games and bot chat are skipped)
          --prefix <word>      username prefix; accounts are @<prefix>_ana, @<prefix>_ben, ... (default pt)
          --accounts <file>    where generated passwords are kept between runs (default playtest-accounts.json)
          --report <file>      Markdown report path (default reports/playtest-<time>.md)
          --cleanup            delete the test accounts at the end (their games stay, anonymized)
          --yes                don't ask before running against a non-local site
        """;

    public static Options Parse(string[] args)
    {
        string? Get(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        if (args.Contains("--help") || Get("--url") is null) throw new ArgumentException(Usage);
        var url = new Uri(Get("--url")!.TrimEnd('/') + "/");
        var prefix = (Get("--prefix") ?? "pt").ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(prefix, "^[a-z][a-z0-9]{0,8}$")) throw new ArgumentException("--prefix: 1-9 lower-case letters/digits, starting with a letter.");
        return new Options
        {
            Url = url,
            Players = Math.Clamp(int.Parse(Get("--players") ?? "7"), 2, 7),
            Cycles = Math.Max(1, int.Parse(Get("--cycles") ?? "1")),
            Minutes = double.Parse(Get("--minutes") ?? "0", System.Globalization.CultureInfo.InvariantCulture),
            AiCalls = Math.Max(0, int.Parse(Get("--ai-calls") ?? "10")),
            Prefix = prefix,
            AccountsFile = Get("--accounts") ?? (url.IsLoopback ? "playtest-accounts.local.json" : $"playtest-accounts.{url.Host}.json"),
            ReportFile = Get("--report") ?? Path.Combine("reports", $"playtest-{(url.IsLoopback ? "local" : url.Host)}-{DateTime.Now:yyyyMMdd-HHmm}.md"),
            Cleanup = args.Contains("--cleanup"),
            Yes = args.Contains("--yes"),
        };
    }
}
