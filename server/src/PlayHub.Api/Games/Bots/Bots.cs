using PlayHub.Api.Games.Backgammon;

namespace PlayHub.Api.Games.Bots;

public enum BotDifficulty
{
    Easy,
    Medium,
    Hard,
}

public sealed record BotPersona(string Name, string Personality);

public static class BotPersonas
{
    public static readonly IReadOnlyList<BotPersona> All =
    [
        new("Robo Rita", "cheerful and encouraging, loves exclamation marks"),
        new("Captain Byte", "a playful pirate who talks like a pirate"),
        new("Professor Pip", "a polite, slightly nerdy professor"),
        new("Lucky Lou", "superstitious, always talking about luck and charms"),
        new("Grumpy Gus", "mock-grumpy but secretly friendly"),
        new("Zen Zoe", "calm and philosophical"),
        new("Turbo Tim", "an over-excited sports commentator"),
        new("Pixel Pam", "a retro video game fan"),
        new("Chef Remy", "a cheerful chef who uses cooking metaphors"),
        new("Astro Ann", "an astronaut who loves space puns"),
    ];
}

/// <summary>Per-bot memory inside a room. Read and written only while holding the room's lock.</summary>
public sealed class BotState
{
    /// <summary>Read only when the bot decides its next move, so the leader can change it at any time.</summary>
    public required BotDifficulty Difficulty { get; set; }
    public required BotPersona Persona { get; init; }
    /// <summary>When the next pending action (claim, move, roll) is due.</summary>
    public DateTimeOffset? ActAt { get; set; }
    /// <summary>Bingo: card cell → when the bot will "notice" the called word and mark it.</summary>
    public Dictionary<int, DateTimeOffset> MarkAt { get; } = [];
    /// <summary>Backgammon: the remaining steps of the planned play and the turn they belong to.</summary>
    public Queue<BgMove> PlannedMoves { get; } = new();
    public int PlannedTurn { get; set; }

    public void Reset()
    {
        ActAt = null;
        MarkAt.Clear();
        PlannedMoves.Clear();
        PlannedTurn = 0;
    }
}

/// <summary>Human-like reaction times. Bingo has no strategy, so difficulty there is speed and attention.</summary>
public static class BotTiming
{
    public static TimeSpan BingoMark(BotDifficulty d, Random rng)
    {
        var seconds = d switch
        {
            BotDifficulty.Easy => 2 + rng.NextDouble() * 4 + (rng.NextDouble() < 0.3 ? 4 + rng.NextDouble() * 6 : 0), // sometimes "misses" a word for a while
            BotDifficulty.Medium => 1 + rng.NextDouble() * 2.5,
            _ => 0.5 + rng.NextDouble(),
        };
        return TimeSpan.FromSeconds(seconds);
    }

    public static TimeSpan BingoClaim(BotDifficulty d, Random rng) => TimeSpan.FromSeconds(d switch
    {
        BotDifficulty.Easy => 1.5 + rng.NextDouble() * 2,
        BotDifficulty.Medium => 0.8 + rng.NextDouble(),
        _ => 0.3 + rng.NextDouble() * 0.5,
    });

    /// <summary>Think time before a Tic Tac Toe move or a Backgammon roll/step.</summary>
    public static TimeSpan Think(Random rng, double min = 0.6, double max = 1.4) => TimeSpan.FromSeconds(min + rng.NextDouble() * (max - min));
}
