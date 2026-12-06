using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.PlayTest;

/// <summary>What the simulated players do each cycle. Every step reports pass/fail and the run goes on after a failure.</summary>
public sealed partial class Scenarios(Options options, Report report, AiBudget ai, List<Player> players)
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan Push = TimeSpan.FromSeconds(10);
    private readonly Random _rng = new();
    private Guid? _partyId;

    private int N => players.Count;
    private Player P(int i) => players[i % N];

    private static readonly Dictionary<string, string[]> Lines = new()
    {
        ["hello"] = ["hey all!", "hi everyone 👋", "yo", "evening!", "ready when you are", "hello hello"],
        ["luck"] = ["good luck!", "gl hf", "may the best player win", "let's go", "I feel lucky today"],
        ["gg"] = ["gg!", "good game", "wp", "that was close", "rematch?", "gg, fun one"],
        ["party"] = ["who's up for a game?", "bingo later?", "I'm in", "brb 2 min", "let's do backgammon after"],
        ["dm"] = ["hey, want to play later?", "nice game earlier", "did you see that last roll?", "invite me next time", "ok I'm online"],
        ["bot"] = ["nice move", "you're good at this", "how do you always win?", "careful, I'm coming for you", "what's your strategy?"],
    };

    private string Say(string kind) => Lines[kind][_rng.Next(Lines[kind].Length)];
    private Task Think(double min = 0.3, double max = 1.2) => Task.Delay(TimeSpan.FromSeconds(min + _rng.NextDouble() * (max - min)));

    // ================================================================== setup and teardown
    public async Task SetupAsync()
    {
        // Friends: a ring (Ana–Ben–Chen–…) plus Ana with everyone, made by searching and accepting requests.
        var pairs = new HashSet<(int, int)>();
        for (var i = 0; i + 1 < N; i++) pairs.Add((i, i + 1));
        for (var i = 2; i < N; i++) pairs.Add((0, i));
        foreach (var (a, b) in pairs)
            await report.Step("Friends", $"{P(a).Username} and {P(b).Username} become friends", () => EnsureFriendsAsync(P(a), P(b)));
    }

    public async Task TeardownAsync()
    {
        foreach (var p in players) await LeaveAsync(p);
        await LeavePartyAsync();
    }

    // ================================================================== one cycle
    public async Task RunCycleAsync(int cycle)
    {
        foreach (var p in players) p.ClearInbox();
        await SocialAsync(cycle);

        // Two tables play at the same time: Bingo with up to 4 players, and the two-player games with the rest.
        var tableA = players.Take(Math.Min(4, N)).ToList();
        var tableB = players.Skip(4).ToList();
        if (tableB.Count >= 2)
        {
            await Task.WhenAll(BingoWithBotsAsync(tableA, cycle), TwoPlayerGamesAsync(tableB, cycle));
            await Task.WhenAll(StoryDuelAsync(tableA, cycle), TwentyQuestionsAsync(tableB, cycle));
        }
        else
        {
            await BingoWithBotsAsync(tableA, cycle);
            await TwoPlayerGamesAsync(tableA.Take(Math.Min(3, tableA.Count)).ToList(), cycle);
            await StoryDuelAsync(tableA, cycle);
            await TwentyQuestionsAsync(tableA.Take(2).ToList(), cycle);
        }
        await StatsAsync();
        await LeavePartyAsync();
    }

    // ================================================================== rooms and room chat
    private static async Task<string> CreateRoomAsync(Player p, string gameType, string? name, string? password)
    {
        var result = await p.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType, name, password });
        p.Accept(result.GetProperty("room"));
        var code = result.GetProperty("room").GetProperty("code").GetString()!;
        await p.WaitForSnapshotAsync(s => s.GetProperty("code").GetString() == code, Short, "the new room");
        return code;
    }

    private static async Task JoinAsync(Player p, string code, string? password = null)
    {
        var result = await p.Hub.InvokeAsync<JsonElement>("JoinRoom", code, password);
        p.Accept(result.GetProperty("room"));
        await p.WaitForSnapshotAsync(s => s.GetProperty("code").GetString() == code, Short, $"room {code}");
    }

    private static async Task LeaveAsync(Player p)
    {
        try { await p.Hub.InvokeAsync("LeaveRoom"); } catch { /* already out */ }
    }

    /// <summary>Invites friends (or the party) through the site's invite button and has them join from the invite.</summary>
    /// <remarks>Only friends can be invited; anyone else joins by the room code, as if it was shared in a chat.</remarks>
    private async Task InviteAndJoinAsync(Player host, string code, IReadOnlyList<Player> guests, bool viaParty)
    {
        var friends = (await host.GetAsync("/api/friends")).GetProperty("friends").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToHashSet();
        var invited = viaParty && _partyId is not null ? guests.ToList() : guests.Where(g => friends.Contains(g.Id)).ToList();
        if (invited.Count > 0)
            await host.PostAsync("/api/invites", viaParty && _partyId is { } party ? new { partyId = party } : new { userIds = invited.Select(g => g.Id).ToArray() });
        await Task.WhenAll(guests.Select(async g =>
        {
            if (invited.Contains(g)) await g.WaitForInviteAsync(i => i.GetProperty("code").GetString() == code, Push, $"an invite to {code}");
            await Think(0.5, 2.5);
            await JoinAsync(g, code);
        }));
    }

    private static bool IsFrom(JsonElement m, Guid id) =>
        m.GetProperty("userId").ValueKind == JsonValueKind.String && m.GetProperty("userId").GetGuid() == id;

    private async Task RoomChatAsync(string area, IReadOnlyList<Player> people, string kind)
    {
        if (people.Count < 2) return;
        await report.Step(area, $"room chat between {people.Count} players", async () =>
        {
            var slowest = 0.0;
            foreach (var speaker in people)
            {
                var text = Say(kind);
                var sent = DateTimeOffset.UtcNow;
                await speaker.Hub.InvokeAsync("SendChat", text);
                foreach (var listener in people.Where(x => x != speaker))
                {
                    var got = await listener.WaitForChatAsync(m => IsFrom(m, speaker.Id) && m.GetProperty("text").GetString() == text
                        && m.GetProperty("_receivedAt").GetDateTimeOffset() >= sent, Push, "room chat line");
                    var ms = (got.GetProperty("_receivedAt").GetDateTimeOffset() - sent).TotalMilliseconds;
                    report.Delay("room chat", ms);
                    slowest = Math.Max(slowest, ms);
                }
                await Think(0.4, 1.5);
            }
            return $"slowest delivery {slowest:0} ms";
        });
    }

    /// <summary>Talks to a bot: by name in a group, or plainly when alone with bots. Costs one AI call.</summary>
    private async Task BotChatAsync(string area, Player p, bool alone)
    {
        var bot = p.Snapshot?.GetProperty("members").EnumerateArray().FirstOrDefault(m => m.GetProperty("isBot").GetBoolean());
        if (bot is not { ValueKind: JsonValueKind.Object } b) return;
        var botId = b.GetProperty("userId").GetGuid();
        var botName = b.GetProperty("displayName").GetString()!;
        await report.Step(area, alone ? $"{p.Username} chats with {botName} (alone, no name needed)" : $"{p.Username} talks to {botName} by name", async () =>
        {
            ai.Use("bot chat");
            var first = botName.Split(' ')[0];
            var text = alone ? Say("bot") : $"{first}, {Say("bot")}";
            var sent = DateTimeOffset.UtcNow;
            await p.Hub.InvokeAsync("SendChat", text);
            await p.WaitForTypingAsync(t => t.GetProperty("userId").GetGuid() == botId && t.GetProperty("_receivedAt").GetDateTimeOffset() >= sent,
                TimeSpan.FromSeconds(15), $"\"{botName} is typing\"");
            var reply = await p.WaitForChatAsync(m => IsFrom(m, botId) && m.GetProperty("_receivedAt").GetDateTimeOffset() >= sent,
                TimeSpan.FromSeconds(40), $"a reply from {botName}");
            _mentionReplies.AddOrUpdate(p.Username, 1, (_, n) => n + 1);
            var ms = (reply.GetProperty("_receivedAt").GetDateTimeOffset() - sent).TotalMilliseconds;
            report.Delay("bot reply", ms);
            return $"\"{Player.Trim(reply.GetProperty("text").GetString()!)}\" after {ms / 1000:0.0}s";
        });
    }

    /// <summary>
    /// Bots also comment on game events on their own (a won round, a hit), and each comment is an AI call. A bot game first
    /// reserves an estimate from the AI limit (and is skipped if it doesn't fit), then counts the comments that really came.
    /// </summary>
    private async Task WithBotCommentsAsync(string area, string what, Player watcher, int reserve, Func<Task> game, Func<Task>? withoutBots = null)
    {
        if (!ai.TryUse("bot comments", reserve))
        {
            report.Add(area, what, Outcome.Skip, $"AI limit ({ai.Used}/{ai.Limit}) leaves no room for bot comments: skipped to save API usage"
                + (withoutBots is null ? "" : "; playing without bots instead"));
            if (withoutBots is not null) await withoutBots();
            return;
        }
        var since = DateTimeOffset.UtcNow;
        try
        {
            await game();
        }
        finally
        {
            var bots = watcher.SeenBotIds;
            var lines = watcher.ChatSince(since).Count(m => m.GetProperty("userId").ValueKind == JsonValueKind.String && bots.Contains(m.GetProperty("userId").GetGuid()));
            var replies = _mentionReplies.TryRemove(watcher.Username, out var n) ? n : 0;
            ai.Settle("bot comments", reserve, Math.Max(0, lines - replies));
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _mentionReplies = new();

    // Reserved AI calls for bots' own comments, from what local runs showed per game.
    private Task BingoWithBotsAsync(List<Player> table, int cycle) =>
        WithBotCommentsAsync("Bingo", "the Bingo game with bots", table[Math.Min(1, table.Count - 1)], reserve: 4,
            () => BingoAsync(table, cycle, withBots: true), withoutBots: () => BingoAsync(table, cycle, withBots: false));

    // ================================================================== history, stats, leaderboard
    private async Task StatsAsync()
    {
        foreach (var p in players)
        {
            await report.Step("History", $"{p.Username}'s games log, stats and leaderboards load", async () =>
            {
                var games = await p.GetAsync("/api/games?mine=true");
                await p.GetAsync("/api/me/stats");
                foreach (var type in new[] { "bingo", "tictactoe", "backgammon", "twentyq", "storyduel" })
                    await p.GetAsync($"/api/leaderboard?gameType={type}");
                var items = games.ValueKind == JsonValueKind.Object && games.TryGetProperty("items", out var it) ? it.GetArrayLength()
                    : games.ValueKind == JsonValueKind.Array ? games.GetArrayLength() : -1;
                if (items == 0) throw new PlayTestException("games log is empty after playing");
                return $"{items} games in the log";
            });
        }
    }

    // ================================================================== helpers
    private static async Task Until(Func<bool> condition, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(100);
        }
        throw new PlayTestException($"timed out waiting for {what}");
    }

    private static async Task Until(Func<Task<bool>> condition, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(250);
        }
        throw new PlayTestException($"timed out waiting for {what}");
    }
}
