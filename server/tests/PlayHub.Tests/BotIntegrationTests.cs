using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.Tests;

public class BotIntegrationTests : IClassFixture<FastBotsFactory>
{
    private readonly FastBotsFactory _factory;

    public BotIntegrationTests(FastBotsFactory factory) => _factory = factory;

    private static string Unique(string name) => $"{name}{Guid.NewGuid().ToString("N")[..6]}";

    private static async Task<string> CreateRoomAsync(TestPlayer p, string gameType)
    {
        var created = await p.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType, name = "Bots" });
        return created.GetProperty("room").GetProperty("code").GetString()!;
    }

    [Fact]
    public async Task Tic_tac_toe_against_a_bot_is_played_and_kept_out_of_stats_and_leaderboard()
    {
        await using var tal = await _factory.LoginAsync(Unique("Tal"));
        await tal.ConnectAsync();
        await CreateRoomAsync(tal, "tictactoe");

        var ex = await Assert.ThrowsAsync<HubException>(() => tal.Hub.InvokeAsync("StartGame"));
        Assert.Contains("add a bot", ex.Message);

        await tal.Hub.InvokeAsync("AddBot", "Hard");
        var lobby = await tal.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 2);
        var bot = lobby.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("isBot").GetBoolean());
        Assert.Equal("Hard", bot.GetProperty("botDifficulty").GetString());

        ex = await Assert.ThrowsAsync<HubException>(() => tal.Hub.InvokeAsync("AddBot", "Easy"));
        Assert.Contains("full", ex.Message);

        // The room is full, so the level is changed in place rather than by swapping bots.
        await tal.Hub.InvokeAsync("SetBotDifficulty", bot.GetProperty("userId").GetGuid(), "Easy");
        await tal.WaitForSnapshotAsync(s => s.GetProperty("members").EnumerateArray()
            .Any(m => m.GetProperty("isBot").GetBoolean() && m.GetProperty("botDifficulty").GetString() == "Easy"));
        await tal.Hub.InvokeAsync("SetBotDifficulty", bot.GetProperty("userId").GetGuid(), "Hard");
        await tal.WaitForSnapshotAsync(s => s.GetProperty("members").EnumerateArray()
            .Any(m => m.GetProperty("isBot").GetBoolean() && m.GetProperty("botDifficulty").GetString() == "Hard"));

        // Alone with a bot, it answers even when its name isn't in the message.
        await tal.Hub.InvokeAsync("SendChat", "good luck, have fun");
        var mine = await tal.WaitForChatAsync(m => m.GetProperty("text").GetString() == "good luck, have fun");
        var botId = bot.GetProperty("userId").GetGuid();
        await tal.WaitForChatAsync(m => m.GetProperty("userId").ValueKind == JsonValueKind.String && m.GetProperty("userId").GetGuid() == botId
            && m.GetProperty("sentAt").GetDateTimeOffset() > mine.GetProperty("sentAt").GetDateTimeOffset(), 10000);

        await tal.Hub.InvokeAsync("StartGame");

        // Play the first free cell whenever it is our turn; the Hard bot plays perfectly on 3x3, so we can't win.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        JsonElement match;
        long seen = 0;
        while (true)
        {
            Assert.True(DateTime.UtcNow < deadline, "round did not finish");
            var snapshot = await tal.WaitForSnapshotAsync(s => s.GetProperty("version").GetInt64() > seen &&
                s.GetProperty("ticTacToe").GetProperty("match") is { ValueKind: JsonValueKind.Object } m &&
                (m.GetProperty("status").GetString() != "Playing" || m.GetProperty("currentTurn").GetGuid() == tal.Id));
            match = snapshot.GetProperty("ticTacToe").GetProperty("match");
            if (match.GetProperty("status").GetString() != "Playing") break;
            var cells = match.GetProperty("cells").EnumerateArray().Select(c => c.GetString()).ToList();
            var free = cells.IndexOf("");
            seen = snapshot.GetProperty("version").GetInt64();
            await tal.Hub.InvokeAsync("PlayMove", free / 3, free % 3);
        }
        Assert.NotEqual(tal.Id, match.GetProperty("winnerId").ValueKind == JsonValueKind.Null ? Guid.Empty : match.GetProperty("winnerId").GetGuid());

        // The round is in the games log (with the bot), but not in stats or on the leaderboard.
        var games = await Eventually.GetAsync(
            () => tal.Http.GetFromJsonAsync<JsonElement>("/api/games?mine=true"),
            g => g.GetProperty("total").GetInt32() >= 1);
        var entry = games.GetProperty("items")[0];
        Assert.Equal(1, entry.GetProperty("botCount").GetInt32());
        Assert.Contains(bot.GetProperty("displayName").GetString()!, entry.GetProperty("settingsJson").GetString());
        Assert.Single(entry.GetProperty("participants").EnumerateArray());

        var stats = await tal.Http.GetFromJsonAsync<JsonElement>("/api/me/stats");
        Assert.Equal(0, stats.EnumerateArray().Single(s => s.GetProperty("gameType").GetString() == "tictactoe").GetProperty("played").GetInt32());
        var board = await tal.Http.GetFromJsonAsync<JsonElement>("/api/leaderboard?gameType=tictactoe");
        Assert.DoesNotContain(board.EnumerateArray(), r => r.GetProperty("userId").GetGuid() == tal.Id);
    }

    [Fact]
    public async Task Bingo_bots_mark_and_claim_and_the_game_reaches_a_podium()
    {
        await using var tal = await _factory.LoginAsync(Unique("Tal"));
        await tal.ConnectAsync();
        await CreateRoomAsync(tal, "bingo");
        await tal.Hub.InvokeAsync("AddBot", "Hard");
        await tal.Hub.InvokeAsync("AddBot", "Easy");
        await tal.Hub.InvokeAsync("AddBot", "Medium");
        var bingoLobby = await tal.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 4 && s.GetProperty("bingo").GetProperty("preparingWords").GetBoolean() == false);
        // Bingo is luck: its bots have no level, and it can't be set.
        var bingoBots = bingoLobby.GetProperty("members").EnumerateArray().Where(m => m.GetProperty("isBot").GetBoolean()).ToList();
        Assert.All(bingoBots, b => Assert.Equal(JsonValueKind.Null, b.GetProperty("botDifficulty").ValueKind));
        var noLevel = await Assert.ThrowsAsync<HubException>(() => tal.Hub.InvokeAsync("SetBotDifficulty", bingoBots[0].GetProperty("userId").GetGuid(), "Hard"));
        Assert.Contains("no level", noLevel.Message);

        await tal.Hub.InvokeAsync("StartGame");
        // The human never marks anything; the bots fill the podium.
        var finished = await tal.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Finished", 20000);
        var results = finished.GetProperty("bingo").GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(4, results.Count);
        Assert.All(results.Where(r => r.GetProperty("isWinner").GetBoolean()), r => Assert.NotEqual(tal.Id, r.GetProperty("userId").GetGuid()));
        Assert.True(results.Count(r => r.GetProperty("isWinner").GetBoolean()) >= 1);
    }

    [Fact]
    public async Task Backgammon_against_a_bot_plays_a_whole_game_with_hints_undo_and_a_result()
    {
        await using var tal = await _factory.LoginAsync(Unique("Tal"));
        await tal.ConnectAsync();
        await CreateRoomAsync(tal, "backgammon");
        await tal.Hub.InvokeAsync("AddBot", "Medium");
        await tal.Hub.InvokeAsync("StartGame");

        var hinted = false;
        var undone = false;
        var deadline = DateTime.UtcNow.AddSeconds(60);
        JsonElement match;
        long seen = 0;
        while (true)
        {
            Assert.True(DateTime.UtcNow < deadline, "game did not finish");
            var snapshot = await tal.WaitForSnapshotAsync(s => s.GetProperty("version").GetInt64() > seen &&
                s.GetProperty("backgammon").GetProperty("match") is { ValueKind: JsonValueKind.Object } m &&
                (m.GetProperty("phase").GetString() == "GameOver" || m.GetProperty("toAct").GetGuid() == tal.Id), 10000);
            match = snapshot.GetProperty("backgammon").GetProperty("match");
            var phase = match.GetProperty("phase").GetString();
            if (phase == "GameOver") break;
            var version = snapshot.GetProperty("version").GetInt64();
            seen = version;

            if (phase == "Doubled")
            {
                await tal.Hub.InvokeAsync("BackgammonRespondDouble", true); // the bot doubled us
            }
            else if (phase == "Rolling")
            {
                await tal.Hub.InvokeAsync("BackgammonRoll");
            }
            else
            {
                var legal = match.GetProperty("legalMoves").EnumerateArray().ToList();
                if (legal.Count == 0)
                {
                    await tal.Hub.InvokeAsync("BackgammonEndTurn");
                }
                else
                {
                    if (!hinted)
                    {
                        var hint = await tal.Hub.InvokeAsync<JsonElement>("BackgammonHint");
                        Assert.False(hint.GetProperty("fromAi").GetBoolean()); // no AI model in tests: template text
                        Assert.StartsWith("Play ", hint.GetProperty("text").GetString());
                        var first = hint.GetProperty("moves")[0];
                        Assert.Contains(legal, l => l.GetProperty("from").GetInt32() == first.GetProperty("from").GetInt32() && l.GetProperty("die").GetInt32() == first.GetProperty("die").GetInt32());
                        hinted = true;
                    }
                    var move = legal[0];
                    await tal.Hub.InvokeAsync("BackgammonMove", move.GetProperty("from").GetInt32(), move.GetProperty("die").GetInt32());
                    if (!undone)
                    {
                        var moved = await tal.WaitForSnapshotAsync(s => s.GetProperty("version").GetInt64() > version);
                        Assert.True(moved.GetProperty("backgammon").GetProperty("match").GetProperty("canUndo").GetBoolean());
                        await tal.Hub.InvokeAsync("BackgammonUndo");
                        seen = moved.GetProperty("version").GetInt64();
                        undone = true;
                    }
                }
            }
        }

        Assert.True(hinted);
        Assert.NotNull(match.GetProperty("result").GetString());
        var games = await Eventually.GetAsync(
            () => tal.Http.GetFromJsonAsync<JsonElement>("/api/games?mine=true&gameType=backgammon"),
            g => g.GetProperty("total").GetInt32() >= 1);
        Assert.Equal(1, games.GetProperty("items")[0].GetProperty("botCount").GetInt32());

        // A rematch starts straight away with a fresh opening roll.
        await tal.Hub.InvokeAsync("BackgammonNextGame");
        await tal.WaitForSnapshotAsync(s => s.GetProperty("backgammon").GetProperty("match") is { ValueKind: JsonValueKind.Object } m && m.GetProperty("gameNumber").GetInt32() == 2);
    }

    [Fact]
    public async Task Only_the_leader_adds_bots_and_bots_do_not_keep_a_room_open()
    {
        await using var leader = await _factory.LoginAsync(Unique("Lea"));
        await using var guest = await _factory.LoginAsync(Unique("Gil"));
        await leader.ConnectAsync();
        await guest.ConnectAsync();
        var code = await CreateRoomAsync(leader, "bingo");
        await guest.Hub.InvokeAsync<JsonElement>("JoinRoom", code, null);

        var ex = await Assert.ThrowsAsync<HubException>(() => guest.Hub.InvokeAsync("AddBot", "Easy"));
        Assert.Contains("leader", ex.Message);

        await leader.Hub.InvokeAsync("AddBot", "Easy");
        await guest.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 3);

        // The leader leaves: leadership goes to the human, not the bot.
        await leader.Hub.InvokeAsync("LeaveRoom");
        var after = await guest.WaitForSnapshotAsync(s => s.GetProperty("members").GetArrayLength() == 2 && s.GetProperty("leaderId").GetGuid() != leader.Id);
        Assert.Equal(guest.Id, after.GetProperty("leaderId").GetGuid());
        Assert.Contains(after.GetProperty("members").EnumerateArray(), m => m.GetProperty("isBot").GetBoolean());

        // The last human leaves: the room closes even though a bot is still in it.
        await guest.Hub.InvokeAsync("LeaveRoom");
        var rooms = await Eventually.GetAsync(
            () => guest.Http.GetFromJsonAsync<JsonElement>("/api/rooms?gameType=bingo"),
            r => r.EnumerateArray().All(x => x.GetProperty("code").GetString() != code));
        Assert.DoesNotContain(rooms.EnumerateArray(), r => r.GetProperty("code").GetString() == code);
    }
}
