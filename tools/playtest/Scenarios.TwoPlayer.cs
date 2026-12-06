using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.PlayTest;

/// <summary>Tic Tac Toe and Backgammon, between players and against bots.</summary>
public sealed partial class Scenarios
{
    private async Task TwoPlayerGamesAsync(List<Player> table, int cycle)
    {
        var a = table[0];
        var b = table.Count > 1 ? table[1] : null;
        var c = table.Count > 2 ? table[2] : a;
        if (b is not null) await TicTacToeAsync(a, b, cycle);
        var parallel = new List<Task> { WithBotCommentsAsync("Tic Tac Toe", $"{c.Username} plays a bot", c, reserve: 3, () => TicTacToeVsBotAsync(c, cycle)) };
        if (b is not null && c != a) parallel.Add(BackgammonAsync(a, b, vsBot: false, cycle));
        await Task.WhenAll(parallel);
        if (b is not null && c == a) await BackgammonAsync(a, b, vsBot: false, cycle);
        await WithBotCommentsAsync("Backgammon", $"{c.Username} plays a bot", c, reserve: 10, () => BackgammonAsync(c, null, vsBot: true, cycle));
    }

    // ------------------------------------------------------------------ Tic Tac Toe
    private async Task TicTacToeAsync(Player a, Player b, int cycle)
    {
        const string Area = "Tic Tac Toe";
        string? code = null;
        try
        {
            var (size, seq) = cycle % 2 == 1 ? (3, 3) : (4, 3);
            if (!await report.Step(Area, $"{a.Username} invites {b.Username} to a {size}×{size} match", async () =>
            {
                code = await CreateRoomAsync(a, "tictactoe", null, null);
                await a.Hub.InvokeAsync("UpdateTicTacToeSettings", new { boardSize = size, sequence = seq });
                await InviteAndJoinAsync(a, code, [b], viaParty: false);
                await a.Hub.InvokeAsync("StartGame");
                await a.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Playing", Short, "the match to start");
                return $"room {code}";
            })) return;
            await RoomChatAsync(Area, [a, b], "luck");

            const int Rounds = 3;
            var reconnect = report.Step(Area, $"{b.Username} loses the connection mid-match and comes back", async () =>
            {
                await b.WaitForSnapshotAsync(s => TttMatch(s) is { } m && m.GetProperty("round").GetInt32() >= 2, TimeSpan.FromMinutes(2), "round 2");
                await b.ReconnectAsync();
                await JoinAsync(b, code!);
                if (TttMatch(b.Snapshot!.Value) is null) throw new PlayTestException("the match is gone after rejoining");
                return "rejoined, match still running";
            });
            var results = await Task.WhenAll(TicTacToePlayAsync(a, Rounds, advances: true), TicTacToePlayAsync(b, Rounds, advances: false));
            await reconnect;
            await report.Step(Area, $"{Rounds} rounds played and the scores add up", () =>
            {
                var m = TttMatch(a.Snapshot!.Value)!.Value;
                var wins = m.GetProperty("players").EnumerateArray().Sum(x => x.GetProperty("score").GetInt32());
                var draws = m.GetProperty("draws").GetInt32();
                if (wins + draws != Rounds) throw new PlayTestException($"{wins} wins + {draws} draws ≠ {Rounds} rounds ({string.Join("; ", results)})");
                return Task.FromResult<string?>($"{wins} won, {draws} drawn");
            });
            await RoomChatAsync(Area, [a, b], "gg");
        }
        finally
        {
            await LeaveAsync(a);
            await LeaveAsync(b);
        }
    }

    private static JsonElement? TttMatch(JsonElement s) =>
        s.GetProperty("ticTacToe") is { ValueKind: JsonValueKind.Object } t && t.GetProperty("match") is { ValueKind: JsonValueKind.Object } m ? m : null;

    private async Task TicTacToeVsBotAsync(Player p, int cycle)
    {
        const string Area = "Tic Tac Toe";
        try
        {
            var level = new[] { "Easy", "Medium", "Hard" }[cycle % 3];
            if (!await report.Step(Area, $"{p.Username} plays a {level} bot", async () =>
            {
                await CreateRoomAsync(p, "tictactoe", null, null);
                await p.Hub.InvokeAsync("AddBot", level);
                await p.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 2, Short, "the bot");
                await p.Hub.InvokeAsync("StartGame");
                await p.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Playing", Short, "the match");
                return null;
            })) return;
            await BotChatAsync(Area, p, alone: true);
            await report.Step(Area, $"2 rounds against the {level} bot", async () => await TicTacToePlayAsync(p, 2, advances: true));
        }
        finally { await LeaveAsync(p); }
    }

    private async Task<string> TicTacToePlayAsync(Player p, int rounds, bool advances)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(4);
        while (DateTime.UtcNow < deadline)
        {
            if (p.Snapshot is not { } s || TttMatch(s) is not { } m) { await Task.Delay(200); continue; }
            var status = m.GetProperty("status").GetString();
            var round = m.GetProperty("round").GetInt32();
            if (status != "Playing")
            {
                if (round >= rounds) return $"{p.Username}: round {round} {status}";
                if (advances)
                {
                    await Think(1, 2.5);
                    try { await p.Hub.InvokeAsync("NextRound"); } catch (HubException) { /* the other player was quicker */ }
                }
                await Task.Delay(400);
                continue;
            }
            if (m.GetProperty("currentTurn").GetGuid() != p.Id) { await Task.Delay(150); continue; }
            var me = m.GetProperty("players").EnumerateArray().First(x => x.GetProperty("userId").GetGuid() == p.Id).GetProperty("mark").GetString()!;
            var cells = m.GetProperty("cells").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var size = m.GetProperty("size").GetInt32();
            var move = PickTicTacToe(cells, size, m.GetProperty("sequence").GetInt32(), me);
            await Think(0.4, 1.6);
            var version = s.GetProperty("version").GetInt64();
            try { await p.Hub.InvokeAsync("PlayMove", move / size, move % size); }
            catch (HubException) { await Task.Delay(300); continue; }
            await p.WaitForSnapshotAsync(x => x.GetProperty("version").GetInt64() > version, Short, "the move to show");
        }
        throw new PlayTestException($"{p.Username}: the match didn't finish {rounds} rounds in time");
    }

    /// <summary>Not a genius, not silly: win if possible, block a win, else near the centre or random.</summary>
    private int PickTicTacToe(string[] cells, int size, int seq, string me)
    {
        var them = me == "X" ? "O" : "X";
        var empty = Enumerable.Range(0, cells.Length).Where(i => cells[i] == "").ToList();
        foreach (var mark in new[] { me, them })
            foreach (var i in empty)
            {
                cells[i] = mark;
                var wins = Wins(cells, size, seq, mark);
                cells[i] = "";
                if (wins) return i;
            }
        var centre = empty.OrderBy(i => Math.Abs(i / size - (size - 1) / 2.0) + Math.Abs(i % size - (size - 1) / 2.0)).First();
        return _rng.NextDouble() < 0.6 ? centre : empty[_rng.Next(empty.Count)];
    }

    private static bool Wins(string[] c, int n, int k, string mark)
    {
        int[][] dirs = [[0, 1], [1, 0], [1, 1], [1, -1]];
        for (var r = 0; r < n; r++)
            for (var col = 0; col < n; col++)
                foreach (var d in dirs)
                {
                    var ok = true;
                    for (var step = 0; step < k && ok; step++)
                    {
                        int rr = r + d[0] * step, cc = col + d[1] * step;
                        ok = rr >= 0 && rr < n && cc >= 0 && cc < n && c[rr * n + cc] == mark;
                    }
                    if (ok) return true;
                }
        return false;
    }

    // ------------------------------------------------------------------ Backgammon
    private async Task BackgammonAsync(Player a, Player? b, bool vsBot, int cycle)
    {
        const string Area = "Backgammon";
        try
        {
            if (!await report.Step(Area, vsBot ? $"{a.Username} plays a bot" : $"{a.Username} invites {b!.Username}", async () =>
            {
                var code = await CreateRoomAsync(a, "backgammon", null, null);
                if (vsBot)
                {
                    await a.Hub.InvokeAsync("AddBot", cycle % 2 == 0 ? "Hard" : "Medium");
                    await a.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 2, Short, "the bot");
                }
                else
                {
                    await InviteAndJoinAsync(a, code, [b!], viaParty: false);
                }
                await a.Hub.InvokeAsync("StartGame");
                await a.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Playing", Short, "the match");
                return $"room {code}";
            })) return;
            if (!vsBot) await RoomChatAsync(Area, [a, b!], "luck");

            Task<string>[] plays = vsBot ? [BackgammonPlayAsync(a, wantsHint: true)] : [BackgammonPlayAsync(a, false), BackgammonPlayAsync(b!, false)];
            await report.Step(Area, vsBot ? $"{a.Username} finishes a game against the bot" : "a full game is played to the end", async () =>
            {
                var outcome = await Task.WhenAll(plays);
                var m = a.Snapshot!.Value.GetProperty("backgammon").GetProperty("match");
                if (m.GetProperty("phase").GetString() != "GameOver") throw new PlayTestException("the game didn't end");
                var winnerId = m.GetProperty("winnerId").GetGuid();
                var winner = m.GetProperty("players").EnumerateArray().First(x => x.GetProperty("userId").GetGuid() == winnerId).GetProperty("name").GetString();
                return $"{winner} wins ({m.GetProperty("result").GetString()}, cube {m.GetProperty("cubeValue").GetInt32()}) · {string.Join("; ", outcome)}";
            });
            if (!vsBot) await RoomChatAsync(Area, [a, b!], "gg");
        }
        finally
        {
            await LeaveAsync(a);
            if (b is not null) await LeaveAsync(b);
        }
    }

    private async Task<string> BackgammonPlayAsync(Player p, bool wantsHint)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(12);
        int turns = 0, doubles = 0, undos = 0;
        var hinted = !wantsHint;
        while (DateTime.UtcNow < deadline)
        {
            if (p.Snapshot is not { } s || s.GetProperty("backgammon").GetProperty("match") is not { ValueKind: JsonValueKind.Object } m) { await Task.Delay(200); continue; }
            var phase = m.GetProperty("phase").GetString();
            if (phase == "GameOver") return $"{p.Username}: {turns} turns, {doubles} doubles, {undos} undo";
            if (m.GetProperty("toAct").GetGuid() != p.Id) { await Task.Delay(150); continue; }
            var version = s.GetProperty("version").GetInt64();
            try
            {
                switch (phase)
                {
                    case "Rolling":
                        if (m.GetProperty("canDouble").GetBoolean() && m.GetProperty("cubeValue").GetInt32() == 1 && _rng.NextDouble() < 0.08)
                        {
                            doubles++;
                            await p.Hub.InvokeAsync("BackgammonDouble");
                        }
                        else
                        {
                            await Think(0.2, 0.8);
                            await p.Hub.InvokeAsync("BackgammonRoll");
                            turns++;
                        }
                        break;
                    case "Doubled":
                        await Think(0.5, 1.5);
                        await p.Hub.InvokeAsync("BackgammonRespondDouble", _rng.NextDouble() < 0.85);
                        break;
                    case "Moving":
                        var legal = m.GetProperty("legalMoves").EnumerateArray().ToList();
                        if (legal.Count == 0)
                        {
                            await p.Hub.InvokeAsync("BackgammonEndTurn");
                            break;
                        }
                        if (!hinted && turns >= 3)
                        {
                            hinted = true;
                            await report.Step("Backgammon", $"{p.Username} asks the coach for a hint", async () =>
                            {
                                ai.Use("coach hint");
                                var hint = await p.Hub.InvokeAsync<JsonElement>("BackgammonHint");
                                return Player.Trim(hint.GetRawText());
                            });
                        }
                        // Prefer bearing off, otherwise any legal step: not clever, not silly.
                        var pick = legal.OrderByDescending(x => x.GetProperty("to").GetInt32() is < 0 or > 23 ? 1 : 0).ThenBy(_ => _rng.Next()).First();
                        await Think(0.15, 0.6);
                        await p.Hub.InvokeAsync("BackgammonMove", pick.GetProperty("from").GetInt32(), pick.GetProperty("die").GetInt32());
                        if (undos == 0 && _rng.NextDouble() < 0.05)
                        {
                            await p.WaitForSnapshotAsync(x => x.GetProperty("version").GetInt64() > version, Short, "the move");
                            var now = p.Snapshot!.Value;
                            if (now.GetProperty("backgammon").GetProperty("match").GetProperty("canUndo").GetBoolean())
                            {
                                undos++;
                                version = now.GetProperty("version").GetInt64();
                                await p.Hub.InvokeAsync("BackgammonUndo");
                            }
                        }
                        break;
                }
            }
            catch (HubException ex)
            {
                report.Add("Backgammon", $"{p.Username} acts while {phase}", Outcome.Fail, ex.Message);
                await Task.Delay(500);
                continue;
            }
            await p.WaitForSnapshotAsync(x => x.GetProperty("version").GetInt64() > version, Short, "the board to update");
        }
        throw new PlayTestException($"{p.Username}: the game didn't end within 12 minutes ({turns} turns)");
    }
}
