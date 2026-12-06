using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.PlayTest;

/// <summary>Bingo: a password room, a party invite, bots, a theme, everyone marking and claiming, a podium.</summary>
public sealed partial class Scenarios
{
    private async Task BingoAsync(List<Player> table, int cycle, bool withBots)
    {
        const string Area = "Bingo";
        var leader = table[0];
        var guests = table.Skip(1).ToList();
        var password = $"pw{cycle}{_rng.Next(1000, 9999)}";
        string? code = null;
        try
        {
            if (!await report.Step(Area, $"{leader.Username} opens a password room", async () =>
            {
                code = await CreateRoomAsync(leader, "bingo", $"Test Bingo {cycle}", password);
                var listed = await leader.GetAsync("/api/rooms?gameType=bingo");
                var mine = listed.EnumerateArray().FirstOrDefault(r => r.GetProperty("code").GetString() == code);
                if (mine.ValueKind != JsonValueKind.Object || !mine.GetProperty("hasPassword").GetBoolean())
                    throw new PlayTestException("room missing from the lobby list or not marked as locked");
                return $"room {code}";
            })) return;

            if (guests.Count > 0)
            {
                await report.Step(Area, "a wrong password is refused", async () =>
                {
                    try { await guests[^1].Hub.InvokeAsync<JsonElement>("JoinRoom", code, "wrong-password"); }
                    catch (HubException ex) { return $"refused: {ex.Message}"; }
                    await LeaveAsync(guests[^1]);
                    throw new PlayTestException("joined with a wrong password");
                });
                await report.Step(Area, _partyId is null ? "friends are invited and join from the invite" : "the party is invited and joins from the invite (no password needed)", async () =>
                {
                    await InviteAndJoinAsync(leader, code!, guests, viaParty: _partyId is not null);
                    return $"{guests.Count} joined";
                });
            }

            await report.Step(Area, withBots ? "a guest can't start; the leader adds 3 bots and kicks one" : "a guest can't start the game", async () =>
            {
                if (guests.Count > 0)
                {
                    var started = false;
                    try { await guests[0].Hub.InvokeAsync("StartGame"); started = true; }
                    catch (HubException) { /* expected */ }
                    if (started) throw new PlayTestException("a guest started the game");
                }
                if (!withBots) return "refused";
                for (var i = 0; i < 3; i++) await leader.Hub.InvokeAsync("AddBot", "Medium");
                var snap = await leader.WaitForSnapshotAsync(s => Bots(s) == 3, Short, "3 bots");
                var kicked = snap.GetProperty("members").EnumerateArray().Last(m => m.GetProperty("isBot").GetBoolean()).GetProperty("userId").GetGuid();
                await leader.Hub.InvokeAsync("Kick", kicked);
                await leader.WaitForSnapshotAsync(s => Bots(s) == 2, Short, "the kicked bot to go");
                if (snap.GetProperty("members").EnumerateArray().Any(m => m.GetProperty("botDifficulty").ValueKind != JsonValueKind.Null))
                    throw new PlayTestException("Bingo bots still show a difficulty");
                return "2 bots stay, no difficulty shown";
            });

            await report.Step(Area, "the leader picks a theme and the words are ready", async () =>
            {
                string theme;
                if (cycle == 1 && withBots && ai.TryUse("bingo theme"))
                {
                    theme = "Things on a pirate ship";
                }
                else
                {
                    var themes = await leader.GetAsync("/api/bingo/themes");
                    var names = themes.EnumerateArray().Select(t => t.ValueKind == JsonValueKind.String ? t.GetString()! : t.GetProperty("name").GetString()!).ToList();
                    theme = names.Count > 0 ? names[_rng.Next(names.Count)] : "Animals";
                }
                var size = cycle % 2 == 1 ? 3 : 4;
                await leader.Hub.InvokeAsync("UpdateBingoSettings", new { cardSize = size, winMode = "Line", drawIntervalSeconds = 3, theme });
                var ready = await leader.WaitForSnapshotAsync(s => s.GetProperty("bingo") is var b && !b.GetProperty("preparingWords").GetBoolean()
                    && b.GetProperty("resolvedTheme").ValueKind == JsonValueKind.String
                    && b.GetProperty("settings").GetProperty("theme").GetString() == theme, TimeSpan.FromSeconds(90), "the words");
                var bv = ready.GetProperty("bingo");
                return $"\"{theme}\" → {bv.GetProperty("resolvedTheme").GetString()} ({bv.GetProperty("wordSource").GetString()}), {size}×{size} card";
            });

            await RoomChatAsync(Area, table, "luck");
            if (guests.Count > 0) await BotChatAsync(Area, guests[0], alone: false);

            if (!await report.Step(Area, "the leader starts the game", async () =>
            {
                await leader.Hub.InvokeAsync("StartGame");
                await leader.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Playing", Short, "the game to start");
                return null;
            })) return;

            // Everyone marks called words at their own speed and claims a line; in even cycles one player drops out.
            var quitter = cycle % 2 == 0 && guests.Count >= 2 ? guests[^1] : null;
            var outcomes = await Task.WhenAll(table.Select(p => BingoPlayAsync(p, p == quitter)));
            var watcher = table.First(p => p != quitter);
            await report.Step(Area, "the game ends with a podium and every player listed", async () =>
            {
                var end = await watcher.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Finished", TimeSpan.FromMinutes(4), "the end of the game");
                var results = end.GetProperty("bingo").GetProperty("results").EnumerateArray().ToList();
                var missing = table.Where(p => results.All(r => r.GetProperty("userId").GetGuid() != p.Id)).ToList();
                if (missing.Count > 0) throw new PlayTestException($"missing from results: {string.Join(", ", missing.Select(m => m.Username))}");
                if (!results.Any(r => r.GetProperty("isWinner").GetBoolean() && r.GetProperty("placement").GetInt32() == 1)) throw new PlayTestException("no first place");
                if (quitter is not null && !results.Any(r => r.GetProperty("userId").GetGuid() == quitter.Id && r.GetProperty("left").GetBoolean()))
                    throw new PlayTestException("the player who left isn't marked as left");
                var podium = results.Where(r => r.GetProperty("isWinner").GetBoolean()).OrderBy(r => r.GetProperty("placement").GetInt32())
                    .Select(r => $"{r.GetProperty("placement").GetInt32()}. {r.GetProperty("name").GetString()}");
                return $"{string.Join(", ", podium)} · {results.Count} listed · {string.Join(", ", outcomes.Where(o => o.Length > 0))}";
            });
            await RoomChatAsync(Area, table.Where(p => p != quitter).ToList(), "gg");

            await report.Step(Area, "back to the lobby, the leader leaves and a person (not a bot) leads", async () =>
            {
                await leader.Hub.InvokeAsync("BackToLobby");
                await leader.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Lobby", Short, "the lobby");
                await LeaveAsync(leader);
                var next = table.FirstOrDefault(p => p != leader && p != quitter);
                if (next is null) return "nobody left to lead";
                var snap = await next.WaitForSnapshotAsync(s => s.GetProperty("leaderId").GetGuid() != leader.Id, Short, "a new leader");
                var newLeader = snap.GetProperty("members").EnumerateArray().First(m => m.GetProperty("isLeader").GetBoolean());
                if (newLeader.GetProperty("isBot").GetBoolean()) throw new PlayTestException("a bot became the leader");
                return $"{newLeader.GetProperty("displayName").GetString()} leads now";
            });
        }
        finally
        {
            foreach (var p in table) await LeaveAsync(p);
        }
    }

    private static int Bots(JsonElement s) => s.GetProperty("members").EnumerateArray().Count(m => m.GetProperty("isBot").GetBoolean());

    private async Task<string> BingoPlayAsync(Player p, bool quitEarly)
    {
        var (min, max) = p.Persona switch { "careful" => (0.6, 1.4), "slow" => (1.5, 3.0), "competitive" => (0.2, 0.6), _ => (0.3, 1.1) };
        var started = DateTime.UtcNow;
        var claimed = false;
        while (DateTime.UtcNow - started < TimeSpan.FromMinutes(4))
        {
            if (p.Snapshot is not { } s) { await Task.Delay(200); continue; }
            if (s.GetProperty("status").GetString() != "Playing") break;
            if (quitEarly && DateTime.UtcNow - started > TimeSpan.FromSeconds(10))
            {
                await LeaveAsync(p);
                return $"{p.DisplayName.Split(' ')[0]} left mid-game";
            }
            var g = s.GetProperty("bingo").GetProperty("game");
            if (g.ValueKind != JsonValueKind.Object || g.GetProperty("yourPlacement").ValueKind == JsonValueKind.Number) { await Task.Delay(300); continue; }
            var card = g.GetProperty("card").EnumerateArray().Select(x => x.GetString()!).ToList();
            var marked = g.GetProperty("marked").EnumerateArray().Select(x => x.GetBoolean()).ToList();
            var drawn = g.GetProperty("drawn").EnumerateArray().Select(x => x.GetString()!).ToHashSet();
            var todo = Enumerable.Range(0, card.Count).FirstOrDefault(i => !marked[i] && drawn.Contains(card[i]), -1);
            if (todo < 0) { await Task.Delay(250); continue; }

            await Think(min, max);
            // The quiet player is sometimes distracted, like a real person.
            if (p.Persona == "quiet" && _rng.NextDouble() < 0.25) await Task.Delay(3000);
            try { await p.Hub.InvokeAsync<bool>("MarkCell", todo); } catch (HubException) { continue; }
            marked[todo] = true;
            if (!claimed && HasLine(marked))
            {
                await Think(0.2, 0.8);
                string outcome;
                try { outcome = (await p.Hub.InvokeAsync<JsonElement>("ClaimBingo")).ToString(); } catch (HubException) { continue; }
                claimed = outcome == "Accepted";
                if (outcome == "NotABingo") report.Add("Bingo", $"{p.Username} claims a full line", Outcome.Fail, "the server said NotABingo");
            }
        }
        return claimed ? $"{p.DisplayName.Split(' ')[0]} claimed" : "";
    }

    private static bool HasLine(IReadOnlyList<bool> m)
    {
        var n = (int)Math.Round(Math.Sqrt(m.Count));
        for (var i = 0; i < n; i++)
        {
            if (Enumerable.Range(0, n).All(j => m[i * n + j])) return true;
            if (Enumerable.Range(0, n).All(j => m[j * n + i])) return true;
        }
        return Enumerable.Range(0, n).All(i => m[i * n + i]) || Enumerable.Range(0, n).All(i => m[i * n + (n - 1 - i)]);
    }
}
