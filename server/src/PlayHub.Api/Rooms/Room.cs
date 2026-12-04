using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bingo;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Api.Rooms;

public enum RoomStatus
{
    Lobby,
    Playing,
    Finished,
}

public sealed record PlayerRef(Guid Id, string Name);

public sealed class RoomMember
{
    public required Guid UserId { get; init; }
    public required string DisplayName { get; set; }
    public DateTimeOffset JoinedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool Connected { get; set; } = true;
    public DateTimeOffset? DisconnectedAt { get; set; }
    /// <summary>Set for computer players. Bots are not users: they have a random id and never connect.</summary>
    public BotState? Bot { get; init; }
    public bool IsBot => Bot is not null;
}

/// <param name="AiInteractionId">Set on bot lines written by the AI model, so players can rate them.</param>
public sealed record ChatMessage(Guid Id, Guid? UserId, string Name, string Text, DateTimeOffset SentAt, bool System, Guid? AiInteractionId = null);

/// <summary>
/// In-memory state of one room. Every read and write must hold <see cref="Gate"/>.
/// Rooms are intentionally not persisted: a restart closes open rooms, finished games are already in the DB.
/// </summary>
public sealed class Room
{
    public const int ChatHistory = 100;

    public object Gate { get; } = new();
    public required string Code { get; init; }
    public required string GameType { get; init; }
    public string? Name { get; init; }
    public string? PasswordHash { get; init; }
    public required int MaxPlayers { get; init; }
    public required Guid LeaderId { get; set; }
    public List<RoomMember> Members { get; } = [];
    public RoomStatus Status { get; set; } = RoomStatus.Lobby;
    public bool Closed { get; set; }
    public long Version { get; set; }
    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActivity { get; private set; } = DateTimeOffset.UtcNow;
    public LinkedList<ChatMessage> Chat { get; } = new();
    /// <summary>Friends invited by a member: they may join without the room password.</summary>
    public HashSet<Guid> Invited { get; } = [];

    // Bingo
    public BingoSettings BingoSettings { get; set; } = new();
    public WordResolution? Words { get; set; }
    public bool PreparingWords { get; set; }
    public int WordsRequestId { get; set; }
    public BingoGame? Bingo { get; set; }
    public IReadOnlyList<BingoStanding>? BingoResults { get; set; }
    public DateTimeOffset? NextDrawAt { get; set; }
    public CancellationTokenSource? LoopCts { get; set; }

    // Tic Tac Toe
    public TicTacToeSettings TicTacToeSettings { get; set; } = new();
    public TicTacToeMatch? TicTacToe { get; set; }

    // Backgammon
    public BackgammonMatch? Backgammon { get; set; }

    // AI-hosted games
    public Games.AiGames.TwentyQuestionsGame? TwentyQ { get; set; }
    public StorySettings StorySettings { get; set; } = new();
    public Games.AiGames.StoryDuelGame? Story { get; set; }

    // Bots
    public DateTimeOffset NextBotChatAt { get; set; }
    public DateTimeOffset NextMentionReplyAt { get; set; }
    /// <summary>Bots removed during the current game (they still appear in the game's own player list).</summary>
    public HashSet<Guid> DepartedBots { get; } = [];
    public IEnumerable<RoomMember> Bots => Members.Where(m => m.IsBot);
    public IEnumerable<RoomMember> Humans => Members.Where(m => !m.IsBot);
    public bool IsBot(Guid userId) => Member(userId)?.IsBot ?? false;

    public void Touch() => LastActivity = DateTimeOffset.UtcNow;

    public RoomMember? Member(Guid userId) => Members.FirstOrDefault(m => m.UserId == userId);

    public ChatMessage AddChat(Guid? userId, string name, string text, bool system = false, Guid? aiInteractionId = null)
    {
        var message = new ChatMessage(Guid.NewGuid(), userId, name, text, DateTimeOffset.UtcNow, system, aiInteractionId);
        Chat.AddLast(message);
        while (Chat.Count > ChatHistory) Chat.RemoveFirst();
        Touch();
        return message;
    }
}
