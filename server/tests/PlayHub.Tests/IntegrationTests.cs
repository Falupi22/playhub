using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.Tests;

public class IntegrationTests : IClassFixture<PlayHubFactory>
{
    private readonly PlayHubFactory _factory;

    public IntegrationTests(PlayHubFactory factory) => _factory = factory;

    private static string Unique(string name) => $"{name}{Guid.NewGuid().ToString("N")[..6]}";

    [Fact]
    public async Task Anonymous_requests_are_rejected_and_csrf_header_is_required()
    {
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/health/ready")).StatusCode);

        var noHeader = await anon.PostAsJsonAsync("/api/auth/dev-login", new { displayName = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/api/does-not-exist")).StatusCode);
    }

    [Fact]
    public async Task Tic_tac_toe_game_is_played_over_signalr_and_recorded_in_stats_history_and_leaderboard()
    {
        await using var alice = await _factory.LoginAsync(Unique("Alice"));
        await using var bob = await _factory.LoginAsync(Unique("Bob"));
        await alice.ConnectAsync();
        await bob.ConnectAsync();

        var created = await alice.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "tictactoe", name = "Duel" });
        var code = created.GetProperty("room").GetProperty("code").GetString()!;

        var ex = await Assert.ThrowsAsync<HubException>(() => alice.Hub.InvokeAsync("StartGame"));
        Assert.Contains("at least 2 players", ex.Message);

        await bob.Hub.InvokeAsync<JsonElement>("JoinRoom", code, null);
        ex = await Assert.ThrowsAsync<HubException>(() => bob.Hub.InvokeAsync("StartGame"));
        Assert.Contains("leader", ex.Message);

        await alice.Hub.InvokeAsync("StartGame");
        await bob.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Playing");

        ex = await Assert.ThrowsAsync<HubException>(() => bob.Hub.InvokeAsync("PlayMove", 1, 1));
        Assert.Contains("not your turn", ex.Message);

        await alice.Hub.InvokeAsync("PlayMove", 0, 0);
        await bob.Hub.InvokeAsync("PlayMove", 1, 0);
        await alice.Hub.InvokeAsync("PlayMove", 0, 1);
        await bob.Hub.InvokeAsync("PlayMove", 1, 1);
        await alice.Hub.InvokeAsync("PlayMove", 0, 2);

        var final = await bob.WaitForSnapshotAsync(s =>
            s.GetProperty("ticTacToe").GetProperty("match") is { ValueKind: JsonValueKind.Object } m && m.GetProperty("status").GetString() == "Won");
        var match = final.GetProperty("ticTacToe").GetProperty("match");
        Assert.Equal(alice.Id, match.GetProperty("winnerId").GetGuid());
        Assert.Equal([0, 1, 2], match.GetProperty("winningLine").EnumerateArray().Select(e => e.GetInt32()));

        // The result is written by a background worker.
        var stats = await Eventually.GetAsync(
            () => alice.Http.GetFromJsonAsync<JsonElement>("/api/me/stats"),
            s => s.EnumerateArray().First(x => x.GetProperty("gameType").GetString() == "tictactoe").GetProperty("wins").GetInt32() == 1);
        var ttt = stats.EnumerateArray().First(x => x.GetProperty("gameType").GetString() == "tictactoe");
        Assert.Equal(1, ttt.GetProperty("played").GetInt32());

        var bobStats = await bob.Http.GetFromJsonAsync<JsonElement>("/api/me/stats");
        Assert.Equal(1, bobStats.EnumerateArray().First(x => x.GetProperty("gameType").GetString() == "tictactoe").GetProperty("losses").GetInt32());

        var history = await alice.Http.GetFromJsonAsync<JsonElement>("/api/games?mine=true&gameType=tictactoe");
        var entry = history.GetProperty("items")[0];
        Assert.Equal(code, entry.GetProperty("roomCode").GetString());
        Assert.Equal(2, entry.GetProperty("participants").GetArrayLength());

        var board = await alice.Http.GetFromJsonAsync<JsonElement>("/api/leaderboard?gameType=tictactoe");
        Assert.Contains(board.EnumerateArray(), e => e.GetProperty("userId").GetGuid() == alice.Id && e.GetProperty("wins").GetInt32() >= 1);

        // Next round: Bob starts.
        await bob.Hub.InvokeAsync("NextRound");
        var round2 = await alice.WaitForSnapshotAsync(s => s.GetProperty("ticTacToe").GetProperty("match") is { ValueKind: JsonValueKind.Object } m && m.GetProperty("round").GetInt32() == 2);
        Assert.Equal(bob.Id, round2.GetProperty("ticTacToe").GetProperty("match").GetProperty("currentTurn").GetGuid());
    }

    [Fact]
    public async Task Bingo_room_with_password_chat_and_live_draws()
    {
        await using var leader = await _factory.LoginAsync(Unique("Lea"));
        await using var guest = await _factory.LoginAsync(Unique("Gus"));
        await leader.ConnectAsync();
        await guest.ConnectAsync();

        var created = await leader.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "bingo", name = "Friday night", password = "s3cret" });
        var room = created.GetProperty("room");
        var code = room.GetProperty("code").GetString()!;
        Assert.True(room.GetProperty("hasPassword").GetBoolean());

        var rooms = await guest.Http.GetFromJsonAsync<JsonElement>("/api/rooms?gameType=bingo");
        Assert.Contains(rooms.EnumerateArray(), r => r.GetProperty("code").GetString() == code && r.GetProperty("name").GetString() == "Friday night");

        var ex = await Assert.ThrowsAsync<HubException>(() => guest.Hub.InvokeAsync<JsonElement>("JoinRoom", code, "wrong"));
        Assert.Contains("Wrong password", ex.Message);
        await guest.Hub.InvokeAsync<JsonElement>("JoinRoom", code, "s3cret");

        await guest.Hub.InvokeAsync("SendChat", "hello <b>there</b>");
        var chat = await leader.WaitForChatAsync(m => m.GetProperty("text").GetString() == "hello <b>there</b>");
        Assert.Equal(guest.Id, chat.GetProperty("userId").GetGuid());

        // Only the leader may change settings; library theme words get prepared.
        await Assert.ThrowsAsync<HubException>(() => guest.Hub.InvokeAsync("UpdateBingoSettings", new { cardSize = 3, winMode = "Line", drawIntervalSeconds = 2, theme = "Space" }));
        await leader.Hub.InvokeAsync("UpdateBingoSettings", new { cardSize = 3, winMode = "Line", drawIntervalSeconds = 2, theme = "Space" });
        var ready = await leader.WaitForSnapshotAsync(s =>
            s.GetProperty("bingo") is var b && !b.GetProperty("preparingWords").GetBoolean() && b.GetProperty("resolvedTheme").GetString() == "Space");
        Assert.Equal("Library", ready.GetProperty("bingo").GetProperty("wordSource").GetString());

        await leader.Hub.InvokeAsync("StartGame");
        var playing = await guest.WaitForSnapshotAsync(s =>
            s.GetProperty("bingo").GetProperty("game") is { ValueKind: JsonValueKind.Object } g && g.GetProperty("drawn").GetArrayLength() >= 1);
        var game = playing.GetProperty("bingo").GetProperty("game");
        Assert.Equal(9, game.GetProperty("card").GetArrayLength());
        Assert.Equal(1, game.GetProperty("targetWinners").GetInt32());

        // A premature claim is rejected; joining mid-game is refused.
        Assert.Equal("NotABingo", await guest.Hub.InvokeAsync<string>("ClaimBingo"));
        await using var late = await _factory.LoginAsync(Unique("Late"));
        await late.ConnectAsync();
        ex = await Assert.ThrowsAsync<HubException>(() => late.Hub.InvokeAsync<JsonElement>("JoinRoom", code, "s3cret"));
        Assert.Contains("in progress", ex.Message);

        // The leader leaves: the game ends (one player left) and the guest becomes leader.
        await leader.Hub.InvokeAsync("LeaveRoom");
        var finished = await guest.WaitForSnapshotAsync(s => s.GetProperty("status").GetString() == "Finished");
        Assert.Equal(guest.Id, finished.GetProperty("leaderId").GetGuid());
        var results = finished.GetProperty("bingo").GetProperty("results");
        Assert.Equal(2, results.GetArrayLength());
        Assert.Equal(guest.Id, results[0].GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task Admin_can_ban_a_player_which_signs_them_out_and_regular_players_cannot_use_admin_api()
    {
        await using var admin = await _factory.LoginAsync(Unique("Admin"), admin: true);
        await using var troll = await _factory.LoginAsync(Unique("Troll"));
        await troll.ConnectAsync();
        await troll.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "bingo" });

        Assert.Equal(HttpStatusCode.Forbidden, (await troll.Http.GetAsync("/api/admin/overview")).StatusCode);

        var users = await admin.Http.GetFromJsonAsync<JsonElement>($"/api/admin/users?search={troll.Name}");
        Assert.Equal(troll.Id, users.GetProperty("items")[0].GetProperty("id").GetGuid());

        var ban = await admin.Http.PostAsJsonAsync($"/api/admin/users/{troll.Id}/ban", new { reason = "Spamming chat" });
        Assert.Equal(HttpStatusCode.NoContent, ban.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await troll.Http.GetAsync("/api/me")).StatusCode);
        await Eventually.GetAsync(() => Task.FromResult(troll.Hub.State), s => s == HubConnectionState.Disconnected);
        Assert.Equal(HubConnectionState.Disconnected, troll.Hub.State);

        var selfBan = await admin.Http.PostAsJsonAsync($"/api/admin/users/{admin.Id}/ban", new { reason = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, selfBan.StatusCode);

        var audit = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/audit");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("action").GetString() == "user.ban" && a.GetProperty("details").GetString() == "Spamming chat");

        var unban = await admin.Http.PostAsJsonAsync($"/api/admin/users/{troll.Id}/unban", new { });
        Assert.Equal(HttpStatusCode.NoContent, unban.StatusCode);
    }

    [Fact]
    public async Task Player_can_rename_export_and_delete_their_account()
    {
        await using var p = await _factory.LoginAsync(Unique("Del"));

        var rename = await p.Http.PatchAsJsonAsync("/api/me", new { displayName = "  New Name  " });
        Assert.Equal(HttpStatusCode.NoContent, rename.StatusCode);
        var bad = await p.Http.PatchAsJsonAsync("/api/me", new { displayName = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var export = await p.Http.GetFromJsonAsync<JsonElement>("/api/me/export");
        Assert.Equal("New Name", export.GetProperty("profile").GetProperty("displayName").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await p.Http.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await p.Http.GetAsync("/api/me")).StatusCode);

        // Signing in again with the same identity creates a fresh account (the old login link was removed).
        await using var again = await _factory.LoginAsync(p.Name);
        Assert.NotEqual(p.Id, again.Id);
    }
}
