using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using PlayHub.PlayTest;

Options options;
try { options = Options.Parse(args); }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }

Console.WriteLine($"PlayHub play-test → {options.Url} · {options.Players} players · " +
    (options.Minutes > 0 ? $"{options.Minutes:0.#} min" : $"{options.Cycles} cycle(s)") + $" · at most {options.AiCalls} AI actions");
if (!options.IsLocal && !options.Yes)
{
    Console.Write($"This creates or reuses {options.Players} test accounts (@{options.Prefix}_…) on {options.Url.Host} and plays real games there. Continue? [y/N] ");
    if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase)) return 1;
}

var personas = new (string Key, string Name, string Persona)[]
{
    ("ana", "Ana", "friendly"), ("ben", "Ben", "competitive"), ("chen", "Chen", "chatty"), ("dana", "Dana", "careful"),
    ("eli", "Eli", "joker"), ("fay", "Fay", "quiet"), ("gil", "Gil", "slow"),
};

// Passwords are generated once per site and kept in a local file (ignored by git), so later runs sign in again.
var accounts = File.Exists(options.AccountsFile)
    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(options.AccountsFile)) ?? []
    : new Dictionary<string, string>();
var report = new Report(options);
var ai = new AiBudget(options.AiCalls);
var players = new List<Player>();
var clock = Stopwatch.StartNew();

try
{
    foreach (var (key, name, persona) in personas.Take(options.Players))
    {
        var username = $"{options.Prefix}_{key}";
        if (!accounts.TryGetValue(username, out var password))
        {
            password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
            accounts[username] = password;
            File.WriteAllText(options.AccountsFile, JsonSerializer.Serialize(accounts, new JsonSerializerOptions { WriteIndented = true }));
        }
        var p = new Player(options.Url, username, $"{name} (test)", persona);
        await report.Step("Accounts", $"@{username} signs up or in with a password", async () =>
        {
            var created = await p.SignInOrRegisterAsync(password);
            await p.ConnectAsync();
            return created ? "new account" : "existing account";
        });
        if (p.Id != Guid.Empty) players.Add(p);
    }
    if (players.Count < 2) throw new PlayTestException("Fewer than 2 players could sign in; nothing to test.");

    var scenarios = new Scenarios(options, report, ai, players);
    await scenarios.SetupAsync();
    for (var cycle = 1; ; cycle++)
    {
        report.Cycle = cycle;
        Console.WriteLine($"\n===== Cycle {cycle} ({clock.Elapsed:h\\:mm\\:ss} elapsed, {ai.Used}/{ai.Limit} AI actions used) =====");
        await scenarios.RunCycleAsync(cycle);
        var more = options.Minutes > 0 ? clock.Elapsed.TotalMinutes < options.Minutes : cycle < options.Cycles;
        if (!more) break;
    }
    await scenarios.TeardownAsync();
}
catch (Exception ex)
{
    report.Add("Run", "stopped early", Outcome.Fail, ex.Message);
}
finally
{
    if (options.Cleanup)
    {
        foreach (var p in players)
            await report.Step("Accounts", $"@{p.Username} deletes the test account", async () =>
            {
                await p.DeleteAsync("/api/me");
                accounts.Remove(p.Username);
                File.WriteAllText(options.AccountsFile, JsonSerializer.Serialize(accounts, new JsonSerializerOptions { WriteIndented = true }));
                return null;
            });
    }
    foreach (var p in players) await p.DisposeAsync();
}

var path = report.Write(options.ReportFile, ai, clock.Elapsed);
Console.WriteLine($"\n{report.Count(Outcome.Pass)} passed, {report.Count(Outcome.Fail)} failed, {report.Count(Outcome.Skip)} skipped · AI actions {ai.Used}/{ai.Limit}");
Console.WriteLine($"Report: {path}");
return report.Count(Outcome.Fail) == 0 ? 0 : 1;
