using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PlayHub.Api.Auth;
using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bingo;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Api.Rooms;

/// <summary>Tracks live connections so a banned user can be disconnected immediately.</summary>
public sealed class ConnectionRegistry
{
    private readonly ConcurrentDictionary<string, (Guid UserId, HubCallerContext Context)> _connections = new();

    /// <summary>Returns true when this is the user's first connection (they just came online).</summary>
    public bool Add(Guid userId, HubCallerContext context)
    {
        _connections[context.ConnectionId] = (userId, context);
        return _connections.Values.Count(c => c.UserId == userId) == 1;
    }

    public bool IsOnline(Guid userId) => _connections.Values.Any(c => c.UserId == userId);

    /// <summary>Returns how many connections the user still has.</summary>
    public int Remove(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var removed)) return 0;
        return _connections.Values.Count(c => c.UserId == removed.UserId);
    }

    public int Count => _connections.Count;

    public int OnlineUsers => _connections.Values.Select(c => c.UserId).Distinct().Count();

    public void AbortUser(Guid userId)
    {
        foreach (var (_, entry) in _connections.Where(c => c.Value.UserId == userId))
        {
            entry.Context.Abort();
        }
    }
}

public sealed record CreateRoomRequest(string GameType, string? Name, string? Password);

/// <summary>Real-time API. All game rules live in <see cref="RoomService"/>; this class only maps calls.</summary>
[Authorize]
public sealed class GameHub(RoomService rooms, ConnectionRegistry registry, UserService users, IServiceScopeFactory scopes, ILogger<GameHub> logger) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var status = await users.GetStatusAsync(Context.User!.GetUserId());
        if (status is null || !status.CanPlay)
        {
            Context.Abort();
            return;
        }
        if (registry.Add(status.Id, Context)) await PresenceAsync(status.Id, true);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.User!.GetUserId();
        if (registry.Remove(Context.ConnectionId) == 0)
        {
            await rooms.HandleDisconnectedAsync(userId);
            await PresenceAsync(userId, false);
        }
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Friends' lists show who is online; presence must never break connecting.</summary>
    private async Task PresenceAsync(Guid userId, bool online)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<Social.SocialService>().PresenceChangedAsync(userId, online);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify friends about presence of {User}", userId);
        }
    }

    private async Task<PlayerRef> MeAsync()
    {
        var status = await users.GetStatusAsync(Context.User!.GetUserId());
        if (status is null || !status.CanPlay)
        {
            Context.Abort();
            throw new HubException("Your account cannot play right now.");
        }
        return new PlayerRef(status.Id, status.DisplayName);
    }

    public string? CurrentRoom() => rooms.CurrentRoomOf(Context.User!.GetUserId());

    public async Task<JoinResult> CreateRoom(CreateRoomRequest request) =>
        await rooms.CreateRoomAsync(await MeAsync(), request.GameType, request.Name, request.Password);

    public async Task<JoinResult> JoinRoom(string code, string? password) =>
        await rooms.JoinRoomAsync(await MeAsync(), code, password);

    public async Task LeaveRoom() => await rooms.LeaveCurrentRoomAsync((await MeAsync()).Id);

    public async Task SendChat(string text) => await rooms.SendChatAsync(await MeAsync(), text);

    public async Task Kick(Guid userId) => await rooms.KickAsync(await MeAsync(), userId);

    public async Task SetBotDifficulty(Guid botId, BotDifficulty difficulty) => await rooms.SetBotDifficultyAsync(await MeAsync(), botId, difficulty);

    public async Task StartGame() => await rooms.StartAsync(await MeAsync());

    public async Task BackToLobby() => await rooms.BackToLobbyAsync(await MeAsync());

    public async Task UpdateBingoSettings(BingoSettings settings) => await rooms.UpdateBingoSettingsAsync(await MeAsync(), settings);

    public async Task UpdateStorySettings(StorySettings settings) => await rooms.UpdateStorySettingsAsync(await MeAsync(), settings);
    public async Task StorySubmit(string text) => await rooms.StorySubmitAsync(await MeAsync(), text);
    public async Task TwentyQAsk(string text) => await rooms.TwentyQAskAsync(await MeAsync(), text);
    public async Task TwentyQGuess(string text) => await rooms.TwentyQGuessAsync(await MeAsync(), text);
    public async Task TwentyQGiveUp() => await rooms.TwentyQGiveUpAsync(await MeAsync());

    public async Task<bool> MarkCell(int index) => await rooms.BingoMarkAsync(await MeAsync(), index);

    public async Task<ClaimOutcome> ClaimBingo() => await rooms.BingoClaimAsync(await MeAsync());

    public async Task UpdateTicTacToeSettings(TicTacToeSettings settings) => await rooms.UpdateTicTacToeSettingsAsync(await MeAsync(), settings);

    public async Task PlayMove(int row, int col) => await rooms.TicTacToePlayAsync(await MeAsync(), row, col);

    public async Task NextRound() => await rooms.TicTacToeNextRoundAsync(await MeAsync());

    public async Task AddBot(BotDifficulty difficulty) => await rooms.AddBotAsync(await MeAsync(), difficulty);

    public async Task BackgammonRoll() => await rooms.BackgammonRollAsync(await MeAsync());

    public async Task BackgammonMove(int from, int die) => await rooms.BackgammonMoveAsync(await MeAsync(), from, die);

    public async Task BackgammonDouble() => await rooms.BackgammonDoubleAsync(await MeAsync());

    public async Task BackgammonRespondDouble(bool accept) => await rooms.BackgammonRespondDoubleAsync(await MeAsync(), accept);

    public async Task BackgammonUndo() => await rooms.BackgammonUndoAsync(await MeAsync());

    public async Task BackgammonEndTurn() => await rooms.BackgammonEndTurnAsync(await MeAsync());

    public async Task BackgammonNextGame() => await rooms.BackgammonNextGameAsync(await MeAsync());

    public async Task<BgHint> BackgammonHint() => await rooms.BackgammonHintAsync(await MeAsync());
}

/// <summary>Drives bot players: a few times per second each bot whose delay is over takes its next action.</summary>
public sealed class BotDriver(RoomService rooms, Microsoft.Extensions.Options.IOptions<GameOptions> options, ILogger<BotDriver> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(options.Value.BotTickMilliseconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await rooms.TickBotsAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Bot tick failed");
            }
        }
    }
}

public sealed class RoomSweeper(RoomService rooms, ILogger<RoomSweeper> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await rooms.SweepAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Room sweep failed");
            }
        }
    }
}
