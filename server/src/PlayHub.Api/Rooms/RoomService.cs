using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using PlayHub.Api.Ai;
using PlayHub.Api.Data;
using PlayHub.Api.Games.AiGames;
using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bingo;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Api.Rooms;

/// <summary>
/// Owns all live rooms. Hub methods call in here; every room mutation happens under the room's lock,
/// and clients receive a fresh per-user snapshot after each change.
/// </summary>
public sealed partial class RoomService(
    IHubContext<GameHub> hub,
    BingoWordService words,
    GameResultQueue results,
    BotChatQueue botChat,
    BackgammonCoach coach,
    AiGameHost aiHost,
    IOptions<GameOptions> gameOptions,
    ILogger<RoomService> logger)
{
    public const int MaxRoomNameLength = 32;
    public const int MaxPasswordLength = 64;
    public const int MaxChatLength = 300;
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, string> _userRoom = new();
    private readonly PasswordHasher<Room> _hasher = new();
    private readonly GameOptions _options = gameOptions.Value;

    private readonly PartitionedRateLimiter<Guid> _chatLimiter = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetTokenBucketLimiter(id, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 5,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
        }));

    private readonly PartitionedRateLimiter<Guid> _joinLimiter = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetFixedWindowLimiter(id, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    private readonly PartitionedRateLimiter<Guid> _hintLimiter = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetTokenBucketLimiter(id, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 3,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromSeconds(10),
            QueueLimit = 0,
        }));

    public int RoomCount => _rooms.Count;

    /// <summary>Rooms with a game running right now, per game type (for the home page).</summary>
    public IReadOnlyDictionary<string, int> PlayingByGame() =>
        _rooms.Values.Where(r => r.Status == RoomStatus.Playing && !r.Closed)
            .GroupBy(r => r.GameType).ToDictionary(g => g.Key, g => g.Count());

    // ---------------------------------------------------------------- lobby

    public IReadOnlyList<RoomSummary> ListRooms(string? gameType)
    {
        var list = new List<RoomSummary>();
        foreach (var room in _rooms.Values)
        {
            if (gameType is not null && room.GameType != gameType) continue;
            lock (room.Gate)
            {
                if (room.Closed) continue;
                var leader = room.Member(room.LeaderId)?.DisplayName ?? "";
                list.Add(new RoomSummary(room.Code, room.Name, room.GameType, room.PasswordHash is not null, room.Status, room.Members.Count, room.MaxPlayers, leader, room.CreatedAt));
            }
        }
        return list.OrderBy(r => r.Status).ThenByDescending(r => r.CreatedAt).ToList();
    }

    public string? CurrentRoomOf(Guid userId) => _userRoom.TryGetValue(userId, out var code) ? code : null;

    /// <summary>The game type of the room a player is in (shown to friends), or null.</summary>
    public string? CurrentGameOf(Guid userId) =>
        CurrentRoomOf(userId) is { } code && _rooms.TryGetValue(code, out var room) ? room.GameType : null;

    public sealed record InviteInfo(string Code, string GameType, string? Name, bool HasPassword, int Players, int MaxPlayers, bool Playing);

    /// <summary>
    /// Lets the given players into the inviter's current room (no password needed) and returns what the invite shows.
    /// Null when the inviter is not in an open room.
    /// </summary>
    public InviteInfo? Invite(Guid inviterId, IEnumerable<Guid> invitees)
    {
        if (CurrentRoomOf(inviterId) is not { } code || !_rooms.TryGetValue(code, out var room)) return null;
        lock (room.Gate)
        {
            if (room.Closed || room.Members.All(m => m.UserId != inviterId)) return null;
            foreach (var id in invitees.Take(50)) room.Invited.Add(id);
            return new InviteInfo(room.Code, room.GameType, room.Name, room.PasswordHash is not null,
                room.Members.Count, room.MaxPlayers, room.Status == RoomStatus.Playing);
        }
    }

    public async Task<JoinResult> CreateRoomAsync(PlayerRef user, string gameType, string? name, string? password)
    {
        if (!GameTypes.IsValid(gameType)) throw new HubException("Unknown game.");
        if (_rooms.Count >= _options.MaxRooms) throw new HubException("The server is full right now. Please try again later.");

        name = CleanText(name, MaxRoomNameLength);
        password = string.IsNullOrEmpty(password) ? null : password;
        if (password is { Length: > MaxPasswordLength }) throw new HubException($"Passwords can be at most {MaxPasswordLength} characters.");

        await LeaveCurrentRoomAsync(user.Id);

        Room room;
        do
        {
            room = new Room
            {
                Code = NewCode(),
                GameType = gameType,
                Name = string.IsNullOrEmpty(name) ? null : name,
                PasswordHash = password is null ? null : _hasher.HashPassword(null!, password),
                MaxPlayers = GameTypes.IsTwoPlayer(gameType) ? 2 : GameTypes.IsAiHosted(gameType) ? MaxAiGamePlayers : _options.MaxBingoPlayers,
                LeaderId = user.Id,
            };
        } while (!_rooms.TryAdd(room.Code, room));

        JoinResult joined;
        lock (room.Gate)
        {
            room.Members.Add(new RoomMember { UserId = user.Id, DisplayName = user.Name });
            _userRoom[user.Id] = room.Code;
            room.AddChat(null, "PlayHub", $"{user.Name} created the room.", system: true);
            joined = new JoinResult(SnapshotBuilder.Build(room, user.Id), room.Chat.ToList());
        }
        logger.LogInformation("Room {Room} ({Game}) created by {User}", room.Code, gameType, user.Id);

        if (gameType == GameTypes.Bingo) _ = PrepareWordsAsync(room, room.BingoSettings.Theme, user.Id);
        return joined;
    }

    public async Task<JoinResult> JoinRoomAsync(PlayerRef user, string code, string? password)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(code, out var room)) throw new HubException("Room not found.");

        // Re-joining your own room (reconnect, second tab) needs no password.
        if (CurrentRoomOf(user.Id) != room.Code)
        {
            using var lease = _joinLimiter.AttemptAcquire(user.Id);
            if (!lease.IsAcquired) throw new HubException("Too many join attempts. Wait a minute and try again.");
            await LeaveCurrentRoomAsync(user.Id);
        }

        ChatMessage? joinedMessage = null;
        JoinResult result;
        lock (room.Gate)
        {
            if (room.Closed) throw new HubException("Room not found.");
            var member = room.Member(user.Id);
            if (member is null)
            {
                if (room.PasswordHash is not null && !room.Invited.Contains(user.Id) &&
                    (string.IsNullOrEmpty(password) || _hasher.VerifyHashedPassword(room, room.PasswordHash, password) == PasswordVerificationResult.Failed))
                    throw new HubException("Wrong password.");
                if (room.Status == RoomStatus.Playing) throw new HubException("A game is in progress in this room. Try again when it ends.");
                if (room.Members.Count >= room.MaxPlayers) throw new HubException("The room is full.");

                room.Members.Add(new RoomMember { UserId = user.Id, DisplayName = user.Name });
                joinedMessage = room.AddChat(null, "PlayHub", $"{user.Name} joined.", system: true);
            }
            else
            {
                member.Connected = true;
                member.DisconnectedAt = null;
                member.DisplayName = user.Name;
            }
            _userRoom[user.Id] = room.Code;
            room.Touch();
            result = new JoinResult(SnapshotBuilder.Build(room, user.Id), room.Chat.ToList());
        }

        if (joinedMessage is not null) await BroadcastChatAsync(room, joinedMessage);
        await PublishAsync(room);
        return result;
    }

    public async Task LeaveCurrentRoomAsync(Guid userId, string? reason = null)
    {
        if (!_userRoom.TryGetValue(userId, out var code) || !_rooms.TryGetValue(code, out var room))
        {
            _userRoom.TryRemove(userId, out _);
            return;
        }
        await RemoveMemberAsync(room, userId, reason);
    }

    public async Task KickAsync(PlayerRef leader, Guid targetId)
    {
        var room = RequireRoom(leader.Id);
        lock (room.Gate)
        {
            if (room.LeaderId != leader.Id) throw new HubException("Only the room leader can remove players.");
            if (targetId == leader.Id) throw new HubException("You cannot remove yourself. Leave the room instead.");
            if (room.Member(targetId) is null) throw new HubException("That player is not in the room.");
        }
        await RemoveMemberAsync(room, targetId, "You were removed from the room by the leader.");
    }

    /// <summary>Changes a bot's level in a game of skill. It applies from the bot's next move.</summary>
    public async Task SetBotDifficultyAsync(PlayerRef leader, Guid botId, BotDifficulty difficulty)
    {
        var room = RequireRoom(leader.Id);
        ChatMessage message;
        lock (room.Gate)
        {
            if (room.LeaderId != leader.Id) throw new HubException("Only the room leader can change a bot's level.");
            if (!GameTypes.HasBotDifficulty(room.GameType)) throw new HubException("Bots have no level in this game.");
            if (!Enum.IsDefined(difficulty)) throw new HubException("Unknown level.");
            var bot = room.Member(botId)?.Bot ?? throw new HubException("That bot is not in the room.");
            if (bot.Difficulty == difficulty) return;
            bot.Difficulty = difficulty;
            message = room.AddChat(null, "PlayHub", $"{bot.Persona.Name} is now {difficulty.ToString().ToLowerInvariant()}.", system: true);
        }
        await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    /// <summary>Used by admins (ban) and account deletion: removes the user from any room.</summary>
    public Task RemoveUserEverywhereAsync(Guid userId, string reason) => LeaveCurrentRoomAsync(userId, reason);

    private async Task RemoveMemberAsync(Room room, Guid userId, string? reason)
    {
        ChatMessage? message;
        bool closed, wasBot;
        lock (room.Gate)
        {
            var member = room.Member(userId);
            if (member is null || room.Closed)
            {
                _userRoom.TryRemove(new KeyValuePair<Guid, string>(userId, room.Code));
                return;
            }
            wasBot = member.IsBot;
            if (wasBot) room.DepartedBots.Add(userId);
            room.Members.Remove(member);
            _userRoom.TryRemove(new KeyValuePair<Guid, string>(userId, room.Code));
            message = room.AddChat(null, "PlayHub", wasBot ? $"{member.DisplayName} (bot) left." : $"{member.DisplayName} left.", system: true);

            if (room.Status == RoomStatus.Playing) HandlePlayerLeftGame(room, userId);

            // Bots never keep a room alive on their own.
            if (!room.Humans.Any())
            {
                CloseRoom(room);
            }
            else if (room.LeaderId == userId)
            {
                var next = room.Humans.OrderBy(m => !m.Connected).ThenBy(m => m.JoinedAt).First();
                room.LeaderId = next.UserId;
                message = room.AddChat(null, "PlayHub", $"{member.DisplayName} left. {next.DisplayName} is the new leader.", system: true);
            }
            closed = room.Closed;
        }

        if (!wasBot) await hub.Clients.User(userId.ToString()).SendAsync("LeftRoom", new { code = room.Code, reason });
        if (!closed)
        {
            await BroadcastChatAsync(room, message);
            await PublishAsync(room);
        }
    }

    private void CloseRoom(Room room)
    {
        room.Closed = true;
        room.LoopCts?.Cancel();
        foreach (var bot in room.Bots) _userRoom.TryRemove(new KeyValuePair<Guid, string>(bot.UserId, room.Code));
        _rooms.TryRemove(new KeyValuePair<string, Room>(room.Code, room));
        logger.LogInformation("Room {Room} closed", room.Code);
    }

    // ---------------------------------------------------------------- connection lifecycle

    public async Task HandleDisconnectedAsync(Guid userId)
    {
        if (!_userRoom.TryGetValue(userId, out var code) || !_rooms.TryGetValue(code, out var room)) return;
        lock (room.Gate)
        {
            var member = room.Member(userId);
            if (member is null) return;
            member.Connected = false;
            member.DisconnectedAt = DateTimeOffset.UtcNow;
        }
        await PublishAsync(room);
    }

    /// <summary>Periodic cleanup: drops players whose reconnect grace expired and closes idle rooms.</summary>
    public async Task SweepAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var grace = TimeSpan.FromSeconds(_options.ReconnectGraceSeconds);
        var idle = TimeSpan.FromMinutes(_options.IdleRoomMinutes);

        foreach (var room in _rooms.Values)
        {
            List<Guid> expired;
            lock (room.Gate)
            {
                if (room.Closed) continue;
                if (now - room.LastActivity > idle && room.Status != RoomStatus.Playing)
                {
                    expired = room.Humans.Select(m => m.UserId).ToList();
                }
                else
                {
                    expired = room.Members.Where(m => !m.Connected && m.DisconnectedAt is { } at && now - at > grace).Select(m => m.UserId).ToList();
                }
            }
            foreach (var userId in expired)
            {
                await RemoveMemberAsync(room, userId, "You were disconnected for too long.");
            }
        }
    }

    // ---------------------------------------------------------------- chat

    public async Task SendChatAsync(PlayerRef user, string text)
    {
        text = CleanText(text, MaxChatLength);
        if (text.Length == 0) return;
        using var lease = _chatLimiter.AttemptAcquire(user.Id);
        if (!lease.IsAcquired) throw new HubException("You are sending messages too fast.");

        var room = RequireRoom(user.Id);
        ChatMessage message;
        lock (room.Gate)
        {
            if (room.Member(user.Id) is not { IsBot: false }) throw new HubException("You are not in this room.");
            message = room.AddChat(user.Id, user.Name, text);
            // A bot answers when it is named. When you are the only person in the room, one of the bots always answers,
            // since it can only be talking to them; with other people around, bots stay quiet unless named.
            var bots = room.Bots.ToList();
            var replier = bots.FirstOrDefault(b => MentionsName(text, b.DisplayName))
                ?? (bots.Count > 0 && room.Humans.Count() == 1 ? bots[Random.Shared.Next(bots.Count)] : null);
            if (replier is not null) botChat.Enqueue(new BotChatRequest(room.Code, replier.UserId, BotEvent.Mention, user.Name, text, user.Id));
        }
        await BroadcastChatAsync(room, message);
    }

    private static bool MentionsName(string text, string botName) =>
        botName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part.Length >= 3)
            .Any(part => System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{System.Text.RegularExpressions.Regex.Escape(part)}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    // ---------------------------------------------------------------- bots

    public async Task AddBotAsync(PlayerRef leader, BotDifficulty difficulty)
    {
        var room = RequireRoom(leader.Id);
        ChatMessage message;
        Guid botId;
        lock (room.Gate)
        {
            if (room.LeaderId != leader.Id) throw new HubException("Only the room leader can add bots.");
            if (GameTypes.IsAiHosted(room.GameType)) throw new HubException("In this game the AI already plays with you, so there are no bots.");
            if (room.Status == RoomStatus.Playing) throw new HubException("Bots can join between games.");
            if (room.Members.Count >= room.MaxPlayers) throw new HubException("The room is full.");
            if (room.GameType == GameTypes.Bingo && room.Bots.Count() >= _options.MaxBingoBots)
                throw new HubException($"A room can have at most {_options.MaxBingoBots} bots.");
            // Bingo is luck: every bot is the same standard bot there. Difficulty only matters in games of skill.
            var hasDifficulty = GameTypes.HasBotDifficulty(room.GameType);
            if (!hasDifficulty || !Enum.IsDefined(difficulty)) difficulty = BotDifficulty.Medium;

            var persona = BotPersonas.All
                .Where(p => room.Members.All(m => !string.Equals(m.DisplayName, p.Name, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(_ => Random.Shared.Next())
                .FirstOrDefault() ?? throw new HubException("No more bots are available.");

            botId = Guid.NewGuid();
            room.Members.Add(new RoomMember { UserId = botId, DisplayName = persona.Name, Bot = new BotState { Difficulty = difficulty, Persona = persona } });
            _userRoom[botId] = room.Code;
            message = room.AddChat(null, "PlayHub", hasDifficulty
                ? $"{persona.Name} (bot, {difficulty.ToString().ToLowerInvariant()}) joined."
                : $"{persona.Name} (bot) joined.", system: true);
        }
        botChat.Enqueue(new BotChatRequest(room.Code, botId, BotEvent.Joined));
        await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    /// <summary>Called by the chat worker: picks the speaking bot and applies the per-room cooldown, or returns null to stay quiet.</summary>
    public BotChatContext? TakeBotChatTurn(BotChatRequest request)
    {
        if (!_rooms.TryGetValue(request.RoomCode, out var room)) return null;
        lock (room.Gate)
        {
            if (room.Closed) return null;
            var bots = room.Bots.ToList();
            if (bots.Count == 0) return null;
            var bot = request.BotId is { } id ? bots.FirstOrDefault(b => b.UserId == id) : bots[Random.Shared.Next(bots.Count)];
            if (bot?.Bot is null) return null;

            var now = DateTimeOffset.UtcNow;
            if (request.Event == BotEvent.Mention)
            {
                if (now < room.NextMentionReplyAt) return null;
                room.NextMentionReplyAt = now.AddSeconds(2);
            }
            else
            {
                var chance = request.Event switch
                {
                    BotEvent.Joined or BotEvent.BotWon => 1.0,
                    BotEvent.BotLost => 0.8,
                    BotEvent.OtherWon or BotEvent.Draw or BotEvent.BotWasHit => 0.6,
                    _ => 0.45,
                };
                if (now < room.NextBotChatAt || Random.Shared.NextDouble() > chance) return null;
                room.NextBotChatAt = now.AddSeconds(8);
            }
            return new BotChatContext(new PlayerRef(bot.UserId, bot.DisplayName), bot.Bot.Persona, GameLabel(room.GameType), DescribeForBot(room, bot.UserId));
        }
    }

    /// <summary>Tells the people in the bot's room that it is writing a reply (the AI takes a second or two).</summary>
    public async Task BotTypingAsync(PlayerRef bot)
    {
        if (!_userRoom.TryGetValue(bot.Id, out var code) || !_rooms.TryGetValue(code, out var room)) return;
        List<string> members;
        lock (room.Gate) members = room.Humans.Select(m => m.UserId.ToString()).ToList();
        await hub.Clients.Users(members).SendAsync("Typing", new { userId = bot.Id, name = bot.Name });
    }

    public async Task SendBotChatAsync(PlayerRef bot, string text, Guid? aiInteractionId = null)
    {
        if (!_userRoom.TryGetValue(bot.Id, out var code) || !_rooms.TryGetValue(code, out var room)) return;
        ChatMessage message;
        lock (room.Gate)
        {
            if (room.Closed || room.Member(bot.Id) is not { IsBot: true }) return;
            message = room.AddChat(bot.Id, bot.Name, CleanText(text, MaxChatLength), aiInteractionId: aiInteractionId);
        }
        await BroadcastChatAsync(room, message);
    }

    /// <summary>Must hold room.Gate. The room as the bot should picture it, so its chat fits the game it is in.</summary>
    private static string DescribeForBot(Room room, Guid botId)
    {
        var others = room.Members.Where(m => m.UserId != botId).Select(m => m.DisplayName).ToList();
        var who = others.Count switch
        {
            0 => "nobody else is here yet",
            1 => $"a one-on-one game against {others[0]}",
            _ => $"{others.Count} other players: {string.Join(", ", others.Take(6))}",
        };
        return room.GameType switch
        {
            GameTypes.Bingo => $"word Bingo: players mark words on their cards as they are called (theme: {room.BingoSettings.Theme}, no numbers); {who}",
            GameTypes.TicTacToe => $"Tic Tac Toe, {who}",
            GameTypes.Backgammon => $"Backgammon, {who}",
            _ => who,
        };
    }

    private static string GameLabel(string gameType) => gameType switch
    {
        GameTypes.Bingo => "Bingo",
        GameTypes.TicTacToe => "Tic Tac Toe",
        GameTypes.Backgammon => "Backgammon",
        GameTypes.TwentyQuestions => "20 Questions",
        GameTypes.StoryDuel => "Story Duel",
        _ => "game",
    };

    private void ChatAbout(Room room, BotEvent ev, Guid? botId = null, string? other = null) =>
        botChat.Enqueue(new BotChatRequest(room.Code, botId, ev, other));

    /// <summary>
    /// Runs a few times per second: lets every bot in a running game act when its (human-like) delay is over.
    /// Decisions are made under the room lock; the actions then go through the same public methods humans use,
    /// so bots follow exactly the same rules.
    /// </summary>
    public async Task TickBotsAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var speed = _options.BotSpeedFactor;
        var rng = Random.Shared;
        foreach (var room in _rooms.Values)
        {
            var actions = new List<(PlayerRef Bot, Func<PlayerRef, Task> Act)>();
            var overdue = false;
            lock (room.Gate)
            {
                if (room.Closed || room.Status != RoomStatus.Playing) continue;
                overdue = room.Backgammon?.IsOverdue(now) == true;
                foreach (var member in room.Bots)
                {
                    var bot = new PlayerRef(member.UserId, member.DisplayName);
                    var state = member.Bot!;
                    if (room.Bingo is { IsOver: false } bingo) PlanBingo(bingo, bot, state, now, speed, rng, actions);
                    else if (room.TicTacToe is { IsRoundOver: false } ttt) PlanTicTacToe(ttt, bot, state, now, speed, rng, actions);
                    else if (room.Backgammon is { IsGameOver: false } bg) PlanBackgammon(bg, bot, state, now, speed, rng, actions);
                }
            }
            if (overdue) await BackgammonTimeoutAsync(room);
            foreach (var (bot, act) in actions)
            {
                try
                {
                    await act(bot);
                }
                catch (HubException ex)
                {
                    logger.LogDebug("Bot {Bot} action refused: {Reason}", bot.Name, ex.Message);
                }
            }
        }
    }

    private static TimeSpan Scale(TimeSpan delay, double speed) => TimeSpan.FromTicks((long)(delay.Ticks * speed));

    private void PlanBingo(BingoGame game, PlayerRef bot, BotState state, DateTimeOffset now, double speed, Random rng, List<(PlayerRef, Func<PlayerRef, Task>)> actions)
    {
        if (!game.Players.TryGetValue(bot.Id, out var me) || me.Left || me.Placement is not null) return;
        for (int i = 0; i < me.Card.Length; i++)
        {
            if (me.Marked[i] || !game.IsCalled(me.Card[i])) continue;
            if (!state.MarkAt.TryGetValue(i, out var at)) state.MarkAt[i] = now + Scale(BotTiming.BingoMark(state.Difficulty, rng), speed);
            else if (at <= now)
            {
                state.MarkAt.Remove(i);
                var index = i;
                actions.Add((bot, b => BingoMarkAsync(b, index)));
            }
        }
        if (!BingoRules.HasBingo(me.Marked, game.Settings.CardSize, game.Settings.WinMode)) return;
        state.ActAt ??= now + Scale(BotTiming.BingoClaim(state.Difficulty, rng), speed);
        if (state.ActAt <= now)
        {
            state.ActAt = null;
            actions.Add((bot, b => BingoClaimAsync(b)));
        }
    }

    private void PlanTicTacToe(TicTacToeMatch match, PlayerRef bot, BotState state, DateTimeOffset now, double speed, Random rng, List<(PlayerRef, Func<PlayerRef, Task>)> actions)
    {
        if (match.CurrentTurn != bot.Id)
        {
            state.ActAt = null;
            return;
        }
        state.ActAt ??= now + Scale(BotTiming.Think(rng), speed);
        if (state.ActAt > now) return;
        state.ActAt = null;
        var (row, col) = TicTacToeAi.ChooseMove(match.Board, match.Find(bot.Id)!.Mark, state.Difficulty, rng);
        actions.Add((bot, b => TicTacToePlayAsync(b, row, col)));
    }

    private void PlanBackgammon(BackgammonMatch match, PlayerRef bot, BotState state, DateTimeOffset now, double speed, Random rng, List<(PlayerRef, Func<PlayerRef, Task>)> actions)
    {
        if (match.ToAct != bot.Id)
        {
            state.ActAt = null;
            return;
        }
        state.ActAt ??= now + Scale(match.Phase == BgPhase.Moving ? BotTiming.Think(rng, 0.5, 0.9) : BotTiming.Think(rng, 0.7, 1.3), speed);
        if (state.ActAt > now) return;
        state.ActAt = null;
        var color = match.Find(bot.Id)!.Color;

        if (match.Phase == BgPhase.Doubled)
        {
            var take = BackgammonAi.ShouldTake(match.Board, color, state.Difficulty, rng);
            actions.Add((bot, b => BackgammonRespondDoubleAsync(b, take)));
            return;
        }
        if (match.Phase == BgPhase.Rolling)
        {
            var doubling = match.CanDouble(bot.Id) && BackgammonAi.ShouldDouble(match.Board, color, state.Difficulty, rng);
            actions.Add((bot, doubling ? BackgammonDoubleAsync : BackgammonRollAsync));
            return;
        }
        var legal = match.LegalSteps();
        if (legal.Count == 0)
        {
            actions.Add((bot, BackgammonEndTurnAsync));
            return;
        }
        // Plan the whole turn once, then play it one checker at a time so people can follow it.
        if (state.PlannedTurn != match.TurnNumber || state.PlannedMoves.Count == 0 || !legal.Contains(state.PlannedMoves.Peek()))
        {
            state.PlannedMoves.Clear();
            var play = BackgammonAi.Choose(match.Board, match.Find(bot.Id)!.Color, match.Remaining, state.Difficulty, rng);
            foreach (var m in play?.Moves ?? []) state.PlannedMoves.Enqueue(m);
            state.PlannedTurn = match.TurnNumber;
            if (state.PlannedMoves.Count == 0) state.PlannedMoves.Enqueue(legal[0]);
        }
        var step = state.PlannedMoves.Dequeue();
        actions.Add((bot, b => BackgammonMoveAsync(b, step.From, step.Die)));
    }


    // ---------------------------------------------------------------- settings & start

    public async Task UpdateBingoSettingsAsync(PlayerRef user, BingoSettings requested)
    {
        var room = RequireRoom(user.Id);
        string? newTheme = null;
        lock (room.Gate)
        {
            RequireLeaderInLobby(room, user.Id, GameTypes.Bingo);
            var settings = requested.Validate();
            if (!string.Equals(BingoWordService.Normalize(settings.Theme), BingoWordService.Normalize(room.BingoSettings.Theme), StringComparison.Ordinal))
                newTheme = settings.Theme;
            room.BingoSettings = settings;
            room.Touch();
        }
        if (newTheme is not null) _ = PrepareWordsAsync(room, newTheme, user.Id);
        await PublishAsync(room);
    }

    public async Task UpdateTicTacToeSettingsAsync(PlayerRef user, TicTacToeSettings requested)
    {
        var room = RequireRoom(user.Id);
        lock (room.Gate)
        {
            RequireLeaderInLobby(room, user.Id, GameTypes.TicTacToe);
            room.TicTacToeSettings = requested.Validate();
            room.Touch();
        }
        await PublishAsync(room);
    }

    /// <summary>Resolves theme words (DB → AI → library) in the background; the room shows "preparing" meanwhile.</summary>
    private async Task PrepareWordsAsync(Room room, string theme, Guid requestedBy)
    {
        int requestId;
        lock (room.Gate)
        {
            requestId = ++room.WordsRequestId;
            room.PreparingWords = true;
        }
        await PublishAsync(room);

        WordResolution? resolution = null;
        try
        {
            var needed = BingoSettings.MaxCardSize * BingoSettings.MaxCardSize;
            resolution = await words.ResolveAsync(theme, needed, requestedBy, CancellationToken.None, room.Code);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not prepare words for room {Room}", room.Code);
        }

        lock (room.Gate)
        {
            if (room.WordsRequestId != requestId || room.Closed) return; // a newer theme was chosen meanwhile
            room.PreparingWords = false;
            if (resolution is not null) room.Words = resolution;
        }
        await PublishAsync(room);
    }

    public async Task StartAsync(PlayerRef user)
    {
        var room = RequireRoom(user.Id);
        ChatMessage message;
        lock (room.Gate)
        {
            if (room.LeaderId != user.Id) throw new HubException("Only the room leader can start the game.");
            if (room.Status == RoomStatus.Playing) throw new HubException("The game already started.");
            if (GameTypes.IsAiHosted(room.GameType))
            {
                if (!aiHost.IsEnabled) throw new HubException("The AI host is not available right now, so this game can't start.");
            }
            else if (room.Members.Count < 2) throw new HubException("You need at least 2 players to start. Invite someone or add a bot.");

            var players = room.Members.Select(m => (m.UserId, m.DisplayName)).ToList();
            if (GameTypes.IsTwoPlayer(room.GameType) && room.Members.Count != 2)
                throw new HubException($"{GameLabel(room.GameType)} needs exactly 2 players. Add a bot to play against the computer.");
            foreach (var bot in room.Bots) bot.Bot!.Reset();
            room.DepartedBots.Clear();

            if (room.GameType == GameTypes.Bingo)
            {
                if (room.PreparingWords || room.Words is null) throw new HubException("The words for this theme are still being prepared.");
                room.Bingo = new BingoGame(room.BingoSettings, room.Words.Words, players, Random.Shared);
                room.BingoResults = null;
                room.NextDrawAt = DateTimeOffset.UtcNow.AddSeconds(_options.BingoCountdownSeconds);
                room.LoopCts?.Cancel();
                room.LoopCts = new CancellationTokenSource();
                var token = room.LoopCts.Token;
                _ = Task.Run(() => RunBingoLoopAsync(room, token));
            }
            else if (room.GameType == GameTypes.TicTacToe)
            {
                room.TicTacToe = new TicTacToeMatch(room.TicTacToeSettings, players[0], players[1]);
            }
            else if (GameTypes.IsAiHosted(room.GameType))
            {
                StartAiGame(room, players);
            }
            else
            {
                room.Backgammon = new BackgammonMatch(players[0], players[1],
                    turnLimit: _options.BackgammonTurnSeconds > 0 ? TimeSpan.FromSeconds(_options.BackgammonTurnSeconds) : null);
            }
            room.Status = RoomStatus.Playing;
            var opening = room.Backgammon is { } bgm
                ? $" {bgm.Current.Name} wins the opening roll ({bgm.Dice[0]}-{bgm.Dice[1]}) and starts."
                : "";
            message = room.AddChat(null, "PlayHub", $"The game has started. Good luck!{opening}", system: true);
            if (room.Bots.Any()) ChatAbout(room, BotEvent.GameStarted);
        }
        await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    /// <summary>Leader returns a finished room to the lobby to play again.</summary>
    public async Task BackToLobbyAsync(PlayerRef user)
    {
        var room = RequireRoom(user.Id);
        lock (room.Gate)
        {
            if (room.LeaderId != user.Id) throw new HubException("Only the room leader can do that.");
            if (room.Status == RoomStatus.Playing && !(room.TicTacToe?.IsRoundOver ?? false) && !(room.Backgammon?.IsGameOver ?? false)
                && !(room.TwentyQ?.IsOver ?? false) && !(room.Story?.IsOver ?? false))
                throw new HubException("Finish the current game first.");
            room.LoopCts?.Cancel();
            room.Status = RoomStatus.Lobby;
            room.Bingo = null;
            room.BingoResults = null;
            room.TicTacToe = null;
            room.Backgammon = null;
            room.TwentyQ = null;
            room.Story = null;
            room.NextDrawAt = null;
            room.DepartedBots.Clear();
            foreach (var bot in room.Bots) bot.Bot!.Reset();
            room.Touch();
        }
        await PublishAsync(room);
    }

    // ---------------------------------------------------------------- Bingo

    private async Task RunBingoLoopAsync(Room room, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(_options.BingoCountdownSeconds), ct);
            while (!ct.IsCancellationRequested)
            {
                bool finished = false;
                ChatMessage? message = null;
                TimeSpan interval;
                lock (room.Gate)
                {
                    if (room.Closed || room.Bingo is not { IsOver: false } game) return;
                    interval = TimeSpan.FromSeconds(_options.MinDrawIntervalSeconds < BingoSettings.MinInterval
                        ? _options.MinDrawIntervalSeconds
                        : game.Settings.DrawIntervalSeconds);
                    if (game.Draw() is null)
                    {
                        message = FinishBingo(room, "All the words were called.");
                        finished = true;
                    }
                    else
                    {
                        room.NextDrawAt = DateTimeOffset.UtcNow + interval;
                        room.Touch();
                    }
                }
                if (message is not null) await BroadcastChatAsync(room, message);
                await PublishAsync(room);
                if (finished) return;
                await Task.Delay(interval, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Game ended or room closed.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Bingo loop for room {Room} crashed", room.Code);
        }
    }

    public async Task<bool> BingoMarkAsync(PlayerRef user, int index)
    {
        var room = RequireRoom(user.Id);
        bool changed;
        lock (room.Gate)
        {
            if (room.Bingo is not { } game) throw new HubException("No game is running.");
            changed = game.ToggleMark(user.Id, index);
        }
        if (changed) await PublishToAsync(room, user.Id);
        return changed;
    }

    public async Task<ClaimOutcome> BingoClaimAsync(PlayerRef user)
    {
        var room = RequireRoom(user.Id);
        ClaimOutcome outcome;
        var messages = new List<ChatMessage>();
        lock (room.Gate)
        {
            if (room.Bingo is not { } game) throw new HubException("No game is running.");
            outcome = game.Claim(user.Id);
            if (outcome == ClaimOutcome.Accepted)
            {
                var place = game.Players[user.Id].Placement;
                messages.Add(room.AddChat(null, "PlayHub", $"BINGO! {user.Name} takes place #{place}.", system: true));
                if (room.IsBot(user.Id)) ChatAbout(room, BotEvent.BotWon, user.Id);
                else if (room.Bots.Any()) ChatAbout(room, BotEvent.OtherWon, other: user.Name);
                if (game.IsOver) messages.Add(FinishBingo(room, "The podium is complete."));
            }
        }
        foreach (var m in messages) await BroadcastChatAsync(room, m);
        if (outcome == ClaimOutcome.Accepted) await PublishAsync(room);
        return outcome;
    }

    /// <summary>Must hold room.Gate. Ends the game, stores results and queues them for the DB.</summary>
    private ChatMessage FinishBingo(Room room, string why)
    {
        var game = room.Bingo!;
        game.ForceEnd();
        room.LoopCts?.Cancel();
        room.Status = RoomStatus.Finished;
        room.NextDrawAt = null;
        var standings = game.Standings();
        room.BingoResults = standings;
        var bots = standings.Where(s => IsKnownBot(room, s.UserId)).Select(s => new BotResult(s.Name, s.Placement)).ToList();

        results.Enqueue(new GameResult(
            GameTypes.Bingo,
            room.Code,
            room.Name,
            game.StartedAt,
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new { game.Settings.CardSize, game.Settings.WinMode, game.Settings.DrawIntervalSeconds, Theme = room.Words?.Theme, WordsCalled = game.Drawn.Count, Bots = bots }, SettingsJson),
            standings.Where(s => !IsKnownBot(room, s.UserId)).Select(s => new GameParticipant
            {
                UserId = s.UserId,
                Placement = s.Placement,
                Score = s.Matched,
                Result = s.Left ? ParticipantResult.Forfeit : s.IsWinner && s.Placement == 1 ? ParticipantResult.Win : ParticipantResult.Finished,
            }).ToList(),
            bots.Count));

        var winner = standings.FirstOrDefault(s => s.IsWinner);
        return room.AddChat(null, "PlayHub", $"Game over. {why}{(winner is null ? "" : $" Winner: {winner.Name}!")}", system: true);
    }

    // ---------------------------------------------------------------- Tic Tac Toe

    public async Task TicTacToePlayAsync(PlayerRef user, int row, int col)
    {
        var room = RequireRoom(user.Id);
        ChatMessage? message = null;
        lock (room.Gate)
        {
            if (room.TicTacToe is not { } match || room.Status != RoomStatus.Playing) throw new HubException("No game is running.");
            try
            {
                match.Play(user.Id, row, col);
            }
            catch (InvalidMoveException ex)
            {
                throw new HubException(ex.Message);
            }
            if (match.IsRoundOver) message = FinishTicTacToeRound(room, match);
            room.Touch();
        }
        if (message is not null) await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    public async Task TicTacToeNextRoundAsync(PlayerRef user)
    {
        var room = RequireRoom(user.Id);
        lock (room.Gate)
        {
            if (room.TicTacToe is not { } match || room.Status != RoomStatus.Playing) throw new HubException("No match is running.");
            if (match.Find(user.Id) is null) throw new HubException("You are not playing in this match.");
            if (!match.IsRoundOver) throw new HubException("The round is not over yet.");
            match.StartRound();
            room.Touch();
        }
        await PublishAsync(room);
    }

    /// <summary>Must hold room.Gate.</summary>
    private ChatMessage FinishTicTacToeRound(Room room, TicTacToeMatch match)
    {
        var bots = match.Players.Where(p => IsKnownBot(room, p.UserId))
            .Select(p => new BotResult(p.Name, match.Status == RoundStatus.Draw || p.UserId == match.WinnerId ? 1 : 2))
            .ToList();
        var participants = match.Players.Where(p => !IsKnownBot(room, p.UserId)).Select(p => new GameParticipant
        {
            UserId = p.UserId,
            Placement = match.Status == RoundStatus.Draw ? 1 : p.UserId == match.WinnerId ? 1 : 2,
            Score = p.Score,
            Result = match.Status switch
            {
                RoundStatus.Draw => ParticipantResult.Draw,
                RoundStatus.Forfeit when p.UserId != match.WinnerId => ParticipantResult.Forfeit,
                _ => p.UserId == match.WinnerId ? ParticipantResult.Win : ParticipantResult.Loss,
            },
        }).ToList();

        results.Enqueue(new GameResult(
            GameTypes.TicTacToe,
            room.Code,
            room.Name,
            match.RoundStartedAt,
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new { match.Settings.BoardSize, match.Settings.Sequence, match.Round, Moves = match.Board.MoveCount, Bots = bots }, SettingsJson),
            participants,
            bots.Count));
        ReactToResult(room, match.Status == RoundStatus.Draw ? null : match.WinnerId, match.Players.Select(p => (p.UserId, p.Name)));

        var text = match.Status switch
        {
            RoundStatus.Draw => $"Round {match.Round} is a draw.",
            RoundStatus.Forfeit => $"{match.Find(match.WinnerId!.Value)!.Name} wins round {match.Round} by forfeit.",
            _ => $"{match.Find(match.WinnerId!.Value)!.Name} wins round {match.Round}!",
        };
        return room.AddChat(null, "PlayHub", text, system: true);
    }

    /// <summary>Must hold room.Gate.</summary>
    private void HandlePlayerLeftGame(Room room, Guid userId)
    {
        if (room.Bingo is { IsOver: false } bingo)
        {
            bingo.PlayerLeft(userId);
            if (bingo.IsOver) FinishBingo(room, "Not enough players are left.");
        }
        else if (room.TicTacToe is { } match)
        {
            if (!match.IsRoundOver && match.Find(userId) is not null)
            {
                match.Forfeit(userId);
                FinishTicTacToeRound(room, match);
            }
            room.Status = RoomStatus.Finished;
        }
        else if (room.Backgammon is { } bg)
        {
            if (!bg.IsGameOver && bg.Find(userId) is not null)
            {
                bg.Forfeit(userId);
                FinishBackgammonGame(room, bg);
            }
            room.Status = RoomStatus.Finished;
        }
        else
        {
            AiGamePlayerLeft(room, userId);
        }
    }

    /// <summary>Must hold room.Gate. Bots that already left the room are remembered so their results never reach the DB as users.</summary>
    private static bool IsKnownBot(Room room, Guid userId) => room.IsBot(userId) || room.DepartedBots.Contains(userId);

    private sealed record BotResult(string Name, int Placement);

    /// <summary>Must hold room.Gate. Queues a bot reaction to the end of a two-player game.</summary>
    private void ReactToResult(Room room, Guid? winnerId, IEnumerable<(Guid Id, string Name)> players)
    {
        var list = players.ToList();
        var bot = list.FirstOrDefault(p => room.IsBot(p.Id));
        if (bot.Id == Guid.Empty) return;
        var other = list.First(p => p.Id != bot.Id).Name;
        if (winnerId is null) ChatAbout(room, BotEvent.Draw, bot.Id);
        else if (winnerId == bot.Id) ChatAbout(room, BotEvent.BotWon, bot.Id, other);
        else ChatAbout(room, BotEvent.BotLost, bot.Id, other);
    }

    // ---------------------------------------------------------------- Backgammon

    private async Task BackgammonActAsync(PlayerRef user, Func<Room, BackgammonMatch, ChatMessage?> act)
    {
        var room = RequireRoom(user.Id);
        ChatMessage? message;
        lock (room.Gate)
        {
            if (room.Backgammon is not { } match || room.Status != RoomStatus.Playing) throw new HubException("No game is running.");
            try
            {
                message = act(room, match);
            }
            catch (InvalidMoveException ex)
            {
                throw new HubException(ex.Message);
            }
            room.Touch();
        }
        if (message is not null) await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    public Task BackgammonRollAsync(PlayerRef user) => BackgammonActAsync(user, (_, m) =>
    {
        m.Roll(user.Id);
        return null;
    });

    public Task BackgammonMoveAsync(PlayerRef user, int from, int die) => BackgammonActAsync(user, (room, m) =>
    {
        var victim = m.Opponent(user.Id);
        if (m.Move(user.Id, from, die))
        {
            if (room.IsBot(user.Id)) ChatAbout(room, BotEvent.BotHit, user.Id, victim.Name);
            else if (room.IsBot(victim.UserId)) ChatAbout(room, BotEvent.BotWasHit, victim.UserId, user.Name);
        }
        return m.IsGameOver ? FinishBackgammonGame(room, m) : null;
    });

    public Task BackgammonDoubleAsync(PlayerRef user) => BackgammonActAsync(user, (room, m) =>
    {
        m.OfferDouble(user.Id);
        return room.AddChat(null, "PlayHub", $"{user.Name} offers to double: the game would be worth {m.CubeValue * 2}.", system: true);
    });

    public Task BackgammonRespondDoubleAsync(PlayerRef user, bool accept) => BackgammonActAsync(user, (room, m) =>
    {
        m.RespondToDouble(user.Id, accept);
        return accept
            ? room.AddChat(null, "PlayHub", $"{user.Name} accepts. This game is now worth {m.CubeValue}.", system: true)
            : FinishBackgammonGame(room, m);
    });

    /// <summary>Plays for whoever let the clock run out: accepts a double, or rolls and plays the engine's best move.</summary>
    private async Task BackgammonTimeoutAsync(Room room)
    {
        var messages = new List<ChatMessage>();
        lock (room.Gate)
        {
            if (room.Closed || room.Status != RoomStatus.Playing || room.Backgammon is not { } m || !m.IsOverdue(DateTimeOffset.UtcNow)) return;
            var who = m.Find(m.ToAct)!;
            if (m.Phase == BgPhase.Doubled)
            {
                m.RespondToDouble(who.UserId, accept: true);
                messages.Add(room.AddChat(null, "PlayHub", $"{who.Name} ran out of time, so the double was accepted. This game is now worth {m.CubeValue}.", system: true));
            }
            else
            {
                if (m.Phase == BgPhase.Rolling) m.Roll(who.UserId);
                var best = BackgammonAi.RankPlays(m.Board, who.Color, m.Remaining).FirstOrDefault();
                try
                {
                    foreach (var step in best?.Moves ?? [])
                    {
                        if (m.IsGameOver) break;
                        m.Move(who.UserId, step.From, step.Die);
                    }
                }
                catch (InvalidMoveException)
                {
                    // The ranked play no longer fits (moves were made before the timeout): finish with any legal steps.
                }
                while (!m.IsGameOver && m.LegalSteps() is { Count: > 0 } left) m.Move(who.UserId, left[0].From, left[0].Die);
                if (!m.IsGameOver) m.EndTurn(who.UserId);
                messages.Add(room.AddChat(null, "PlayHub", $"{who.Name} ran out of time, so the computer played the turn.", system: true));
                if (m.IsGameOver) messages.Add(FinishBackgammonGame(room, m));
            }
            room.Touch();
        }
        foreach (var message in messages) await BroadcastChatAsync(room, message);
        await PublishAsync(room);
    }

    public Task BackgammonUndoAsync(PlayerRef user) => BackgammonActAsync(user, (_, m) =>
    {
        m.Undo(user.Id);
        return null;
    });

    public Task BackgammonEndTurnAsync(PlayerRef user) => BackgammonActAsync(user, (_, m) =>
    {
        m.EndTurn(user.Id);
        return null;
    });

    public Task BackgammonNextGameAsync(PlayerRef user) => BackgammonActAsync(user, (room, m) =>
    {
        if (m.Find(user.Id) is null) throw new HubException("You are not playing in this match.");
        if (!m.IsGameOver) throw new HubException("The game is not over yet.");
        foreach (var bot in room.Bots) bot.Bot!.Reset();
        m.StartGame();
        return room.AddChat(null, "PlayHub", $"Game {m.GameNumber}: {m.Current.Name} wins the opening roll ({m.Dice[0]}-{m.Dice[1]}) and starts.", system: true);
    });

    /// <summary>The engine picks the best play; the AI model explains it (template text without a model).</summary>
    public async Task<BgHint> BackgammonHintAsync(PlayerRef user)
    {
        using var lease = _hintLimiter.AttemptAcquire(user.Id);
        if (!lease.IsAcquired) throw new HubException("The coach needs a moment. Try again in a few seconds.");

        var room = RequireRoom(user.Id);
        BackgammonBoard board;
        BgColor color;
        List<int> dice;
        lock (room.Gate)
        {
            if (room.Backgammon is not { } match || room.Status != RoomStatus.Playing) throw new HubException("No game is running.");
            if (match.CurrentTurn != user.Id || match.Phase != BgPhase.Moving) throw new HubException("Ask the coach after you roll, on your turn.");
            board = match.Board.Clone();
            color = match.Current.Color;
            dice = match.Remaining.ToList();
        }
        return await coach.HintAsync(board, color, dice, CancellationToken.None, new AiContext(user.Id, room.Code));
    }

    /// <summary>Must hold room.Gate. Stores the finished game and announces it.</summary>
    private ChatMessage FinishBackgammonGame(Room room, BackgammonMatch match)
    {
        var winner = match.Find(match.WinnerId!.Value)!;
        var value = match.Points;
        var bots = match.Players.Where(p => IsKnownBot(room, p.UserId))
            .Select(p => new BotResult(p.Name, p.UserId == winner.UserId ? 1 : 2))
            .ToList();
        var participants = match.Players.Where(p => !IsKnownBot(room, p.UserId)).Select(p => new GameParticipant
        {
            UserId = p.UserId,
            Placement = p.UserId == winner.UserId ? 1 : 2,
            Score = p.UserId == winner.UserId ? value : 0,
            Result = p.UserId == winner.UserId ? ParticipantResult.Win : match.Forfeited ? ParticipantResult.Forfeit : ParticipantResult.Loss,
        }).ToList();

        results.Enqueue(new GameResult(
            GameTypes.Backgammon,
            room.Code,
            room.Name,
            match.GameStartedAt,
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new { Game = match.GameNumber, match.Result, Points = value, Cube = match.CubeValue, Forfeit = match.Forfeited, Declined = match.Declined, Bots = bots }, SettingsJson),
            participants,
            bots.Count));
        ReactToResult(room, winner.UserId, match.Players.Select(p => (p.UserId, p.Name)));

        var kind = match.Forfeited ? " by forfeit" : match.Declined ? " (double declined)" : match.Result switch
        {
            BgResult.Gammon => " with a gammon",
            BgResult.Backgammon => " with a backgammon",
            _ => "",
        };
        return room.AddChat(null, "PlayHub", $"{winner.Name} wins game {match.GameNumber}{kind} (+{value} point{(value > 1 ? "s" : "")}).", system: true);
    }


    // ---------------------------------------------------------------- publishing

    /// <summary>Sends each member their own snapshot (Bingo cards are private).</summary>
    public async Task PublishAsync(Room room)
    {
        List<(Guid userId, RoomSnapshot snapshot)> snapshots;
        lock (room.Gate)
        {
            if (room.Closed) return;
            room.Version++;
            snapshots = room.Humans.Select(m => (m.UserId, SnapshotBuilder.Build(room, m.UserId))).ToList();
        }
        await Task.WhenAll(snapshots.Select(s => hub.Clients.User(s.userId.ToString()).SendAsync("RoomUpdated", s.snapshot)));
    }

    private async Task PublishToAsync(Room room, Guid userId)
    {
        RoomSnapshot snapshot;
        lock (room.Gate)
        {
            if (room.IsBot(userId)) return;
            room.Version++;
            snapshot = SnapshotBuilder.Build(room, userId);
        }
        await hub.Clients.User(userId.ToString()).SendAsync("RoomUpdated", snapshot);
    }

    private async Task BroadcastChatAsync(Room room, ChatMessage message)
    {
        List<string> members;
        lock (room.Gate) members = room.Humans.Select(m => m.UserId.ToString()).ToList();
        await hub.Clients.Users(members).SendAsync("ChatMessage", message);
    }

    // ---------------------------------------------------------------- helpers

    private Room RequireRoom(Guid userId)
    {
        if (_userRoom.TryGetValue(userId, out var code) && _rooms.TryGetValue(code, out var room)) return room;
        throw new HubException("You are not in a room.");
    }

    private static void RequireLeaderInLobby(Room room, Guid userId, string gameType)
    {
        if (room.GameType != gameType) throw new HubException("Wrong game for this room.");
        if (room.LeaderId != userId) throw new HubException("Only the room leader can change settings.");
        if (room.Status == RoomStatus.Playing) throw new HubException("Settings cannot change during a game.");
    }

    public static string CleanText(string? text, int max)
    {
        var cleaned = new string((text ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > max ? cleaned[..max] : cleaned;
    }

    private static string NewCode() => RandomNumberGenerator.GetString(CodeAlphabet, 6);
}
