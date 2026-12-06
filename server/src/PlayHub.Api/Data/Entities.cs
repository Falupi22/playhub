namespace PlayHub.Api.Data;

public enum UserRole
{
    Player = 0,
    Admin = 1,
}

/// <summary>A person who signed in through an external (SSO) provider.</summary>
public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Free-form name shown in games and chat; several players may share one.</summary>
    public required string DisplayName { get; set; }
    /// <summary>Lower-case display name, for search. Null once the account is deleted.</summary>
    public string? NormalizedName { get; set; }
    /// <summary>
    /// The player's unique @handle (stored lower-case, without the @): one word, see <see cref="Auth.Usernames"/>.
    /// Null until the player picks one after their first sign-in, and again once the account is deleted.
    /// </summary>
    public string? Username { get; set; }
    public string? Email { get; set; }
    /// <summary>Lower-case email; unique among accounts. Search by email only matches it exactly.</summary>
    public string? NormalizedEmail { get; set; }
    public string? AvatarUrl { get; set; }
    public UserRole Role { get; set; } = UserRole.Player;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsBanned { get; set; }
    public string? BanReason { get; set; }
    public DateTimeOffset? BannedAt { get; set; }
    public Guid? BannedById { get; set; }

    /// <summary>Set when the user deleted their account; personal data is wiped at that moment.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    public List<UserLogin> Logins { get; set; } = [];
}

/// <summary>Links a user to an identity at an external provider (google, microsoft, github, dev).</summary>
public class UserLogin
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public required string Provider { get; set; }
    public required string ProviderKey { get; set; }
    /// <summary>Only for <see cref="Auth.PasswordAuth.Provider"/> logins: the salted PBKDF2 hash (never the password).</summary>
    public string? PasswordHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public User? User { get; set; }
}

public static class GameTypes
{
    public const string Bingo = "bingo";
    public const string TicTacToe = "tictactoe";
    public const string Backgammon = "backgammon";
    public const string TwentyQuestions = "twentyq";
    public const string StoryDuel = "storyduel";
    public static readonly string[] All = [Bingo, TicTacToe, Backgammon, TwentyQuestions, StoryDuel];
    public static bool IsValid(string? value) => value is Bingo or TicTacToe or Backgammon or TwentyQuestions or StoryDuel;
    /// <summary>Games hosted by the AI model: playable alone, no bots, need the model to be on.</summary>
    public static bool IsAiHosted(string value) => value is TwentyQuestions or StoryDuel;
    /// <summary>Games of skill, where a bot can be easy, medium or hard. Bingo is luck, so its bots have no level.</summary>
    public static bool HasBotDifficulty(string value) => value is TicTacToe or Backgammon;
    /// <summary>Games played by exactly two players (bots included).</summary>
    public static bool IsTwoPlayer(string value) => value is TicTacToe or Backgammon;
}

public enum ParticipantResult
{
    Win = 0,
    Loss = 1,
    Draw = 2,
    /// <summary>Finished the game without winning (e.g. a Bingo player outside the podium).</summary>
    Finished = 3,
    Forfeit = 4,
}

/// <summary>One finished game (a Bingo game, a Tic Tac Toe round or a Backgammon game).</summary>
public class GameRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string GameType { get; set; }
    public required string RoomCode { get; set; }
    public string? RoomName { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    /// <summary>Game-specific settings as JSON, so new games need no schema change.</summary>
    public string SettingsJson { get; set; } = "{}";
    /// <summary>Bots that played. Bots are not users: they are listed in <see cref="SettingsJson"/>, and games with bots
    /// do not count toward stats or leaderboards.</summary>
    public int BotCount { get; set; }
    public List<GameParticipant> Participants { get; set; } = [];
}

public class GameParticipant
{
    public Guid GameRecordId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>1 = first place. Equal placements are allowed (ties).</summary>
    public int Placement { get; set; }
    public ParticipantResult Result { get; set; }
    /// <summary>Game-specific score (Bingo: matched cells).</summary>
    public int Score { get; set; }
    public GameRecord? GameRecord { get; set; }
    public User? User { get; set; }
}

public enum ThemeSource
{
    Library = 0,
    Ai = 1,
}

public class BingoTheme
{
    public int Id { get; set; }
    public required string Name { get; set; }
    /// <summary>Lower-cased, trimmed name used for lookups.</summary>
    public required string NormalizedName { get; set; }
    public ThemeSource Source { get; set; }
    /// <summary>The AI call that produced an AI theme, for feedback.</summary>
    public Guid? AiInteractionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<BingoWord> Words { get; set; } = [];
}

public class BingoWord
{
    public int Id { get; set; }
    public int ThemeId { get; set; }
    public required string Text { get; set; }
    public BingoTheme? Theme { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public required string Action { get; set; }
    public Guid? TargetUserId { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum AiFeature
{
    BingoWords,
    BotChat,
    CoachHint,
    TwentyQuestions,
    StoryWriter,
    StoryJudge,
}

public enum AiOutcome
{
    /// <summary>The model answered and the answer was used.</summary>
    Ok,
    /// <summary>The model answered, but our checks rejected the answer (fallback used).</summary>
    Rejected,
    Failed,
    TimedOut,
    /// <summary>The model declined to answer.</summary>
    Refused,
    /// <summary>Not sent: the daily or monthly spending cap would have been exceeded.</summary>
    OverBudget,
    /// <summary>Not sent: too many calls this minute.</summary>
    Throttled,
}

/// <summary>One call to the AI model: what was asked, what came back, how long it took and what it cost.</summary>
public class AiInteraction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public AiFeature Feature { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public required string SystemPrompt { get; set; }
    public required string UserPrompt { get; set; }
    public string? Response { get; set; }
    public AiOutcome Outcome { get; set; }
    /// <summary>Why it was rejected or failed, or the test-bench verdict.</summary>
    public string? Note { get; set; }
    public int LatencyMs { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    /// <summary>Estimated cost in millionths of a US dollar (integers sum exactly in every database).</summary>
    public long CostMicroUsd { get; set; }
    /// <summary>The player whose action caused the call, if any.</summary>
    public Guid? UserId { get; set; }
    public string? RoomCode { get; set; }
    /// <summary>Set for calls made by a test-bench run.</summary>
    public Guid? EvalRunId { get; set; }
    /// <summary>Test-bench score, 0..1.</summary>
    public double? Score { get; set; }
    public List<AiFeedback> Feedback { get; set; } = [];
}

/// <summary>A player's thumbs up or down on an AI answer (one per player per answer).</summary>
public class AiFeedback
{
    public long Id { get; set; }
    public Guid InteractionId { get; set; }
    public Guid UserId { get; set; }
    public bool Positive { get; set; }
    /// <summary>Optional JSON list of Bingo words the player flagged as not fitting the theme.</summary>
    public string? FlaggedWordsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public AiInteraction? Interaction { get; set; }
}

public enum AiEvalStatus
{
    Running,
    Done,
    Failed,
}

/// <summary>One run of the AI test bench: a fixed set of cases sent to one model and scored automatically.</summary>
public class AiEvalRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public AiEvalStatus Status { get; set; } = AiEvalStatus.Running;
    public Guid StartedById { get; set; }
    public int Cases { get; set; }
    public int Passed { get; set; }
    public double AverageScore { get; set; }
    public int AverageLatencyMs { get; set; }
    public long CostMicroUsd { get; set; }
    public string? Note { get; set; }
}

// ---------------------------------------------------------------- social

public enum FriendshipStatus
{
    Pending,
    Accepted,
}

/// <summary>
/// One row per pair of players. <see cref="PairKey"/> ("smaller-id|larger-id") keeps it unique whichever side asked.
/// A request stays Pending until the other player accepts; declining or unfriending deletes the row.
/// </summary>
public class Friendship
{
    public long Id { get; set; }
    public required string PairKey { get; set; }
    public Guid RequesterId { get; set; }
    public Guid AddresseeId { get; set; }
    public FriendshipStatus Status { get; set; } = FriendshipStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? AcceptedAt { get; set; }

    public static string KeyFor(Guid a, Guid b)
    {
        var (x, y) = (a.ToString(), b.ToString());
        return string.CompareOrdinal(x, y) < 0 ? $"{x}|{y}" : $"{y}|{x}";
    }
}

/// <summary>A private message between two friends.</summary>
public class DirectMessage
{
    public long Id { get; set; }
    public Guid FromId { get; set; }
    public Guid ToId { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>A lasting group of friends (like a console "party") with its own chat, invited to games together.</summary>
public class Party
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<PartyMember> Members { get; set; } = [];
}

public class PartyMember
{
    public long Id { get; set; }
    public Guid PartyId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>The last party message this member has seen, for unread counts.</summary>
    public long LastReadMessageId { get; set; }
    public Party? Party { get; set; }
}

public class PartyMessage
{
    public long Id { get; set; }
    public Guid PartyId { get; set; }
    /// <summary>Null for system lines ("Dana joined").</summary>
    public Guid? UserId { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A message from the public contact form, read in Admin → Inbox.</summary>
public class ContactMessage
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public Guid? UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}
