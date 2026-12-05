using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayHub.Api.Games.AiGames;

public enum HostAnswer
{
    Yes,
    No,
    Sometimes,
    Unknown,
}

public enum QuestionKind
{
    Question,
    Guess,
}

public sealed record TwentyQSecret(string Name, string Category, params string[] Aliases);

public sealed class TwentyQEntry(int id, Guid playerId, string playerName, QuestionKind kind, string text)
{
    public int Id { get; } = id;
    public Guid PlayerId { get; } = playerId;
    public string PlayerName { get; } = playerName;
    public QuestionKind Kind { get; } = kind;
    public string Text { get; } = text;
    /// <summary>Null while the host is thinking (questions only).</summary>
    public HostAnswer? Answer { get; set; }
    public bool Correct { get; set; }
    public Guid? AiInteractionId { get; set; }
}

/// <summary>
/// 20 Questions with an AI host. The server picks the secret from a built-in list (so the model can't pick something
/// unguessable), the model only answers yes / no / sometimes / unknown, and guesses are checked here against the secret's
/// names. Everyone in the room shares the 20 questions; a wrong guess also uses one.
/// </summary>
public sealed partial class TwentyQuestionsGame
{
    public const int Questions = 20;
    public const int MaxTextLength = 120;

    private readonly List<TwentyQEntry> _log = [];
    private int _nextId = 1;

    public TwentyQuestionsGame(IReadOnlyList<(Guid Id, string Name)> players, Random rng, TwentyQSecret? secret = null)
    {
        Players = players;
        Secret = secret ?? Secrets[rng.Next(Secrets.Length)];
    }

    public IReadOnlyList<(Guid Id, string Name)> Players { get; }
    public TwentyQSecret Secret { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<TwentyQEntry> Log => _log;
    public int QuestionsLeft { get; private set; } = Questions;
    public TwentyQEntry? Pending => _log.LastOrDefault(e => e is { Kind: QuestionKind.Question, Answer: null });
    public Guid? WinnerId { get; private set; }
    public bool IsOver { get; private set; }

    /// <summary>Records a question and returns it; the host's answer comes later via <see cref="Answer"/>.</summary>
    public TwentyQEntry Ask(Guid playerId, string text)
    {
        RequirePlaying(playerId);
        if (Pending is not null) throw new InvalidOperationException("Wait for the host to answer the last question.");
        if (QuestionsLeft == 0) throw new InvalidOperationException("No questions left.");
        var entry = new TwentyQEntry(_nextId++, playerId, NameOf(playerId), QuestionKind.Question, text);
        _log.Add(entry);
        QuestionsLeft--;
        return entry;
    }

    /// <summary>
    /// Applies the host's answer. A "yes" to a question that names the secret ("Is it a penguin?") counts as a correct guess.
    /// </summary>
    public void Answer(int entryId, HostAnswer answer, Guid? interactionId)
    {
        var entry = _log.FirstOrDefault(e => e.Id == entryId);
        if (entry is null || entry.Answer is not null || IsOver) return;
        entry.Answer = answer;
        entry.AiInteractionId = interactionId;
        if (answer == HostAnswer.Yes && NamesSecret(entry.Text))
        {
            entry.Correct = true;
            Win(entry.PlayerId);
            return;
        }
        if (QuestionsLeft == 0) IsOver = true;
    }

    /// <summary>The host could not answer (model off, over budget…): the question is returned, nothing is used up.</summary>
    public void Withdraw(int entryId)
    {
        var entry = _log.FirstOrDefault(e => e.Id == entryId);
        if (entry is null || entry.Answer is not null) return;
        _log.Remove(entry);
        QuestionsLeft++;
    }

    public TwentyQEntry Guess(Guid playerId, string text)
    {
        RequirePlaying(playerId);
        if (QuestionsLeft == 0 && Pending is null) throw new InvalidOperationException("No questions left.");
        var entry = new TwentyQEntry(_nextId++, playerId, NameOf(playerId), QuestionKind.Guess, text) { Correct = IsSecret(text) };
        _log.Add(entry);
        if (entry.Correct)
        {
            Win(playerId);
        }
        else
        {
            QuestionsLeft = Math.Max(0, QuestionsLeft - 1);
            if (QuestionsLeft == 0 && Pending is null) IsOver = true;
        }
        return entry;
    }

    /// <summary>The players stop and see the answer. Counts as not solved.</summary>
    public bool GaveUp { get; private set; }

    public void GiveUp()
    {
        if (IsOver) throw new InvalidOperationException("The game is already over.");
        GaveUp = true;
        IsOver = true;
    }

    public void PlayerLeft(Guid playerId)
    {
        // Solo games end when the player leaves; with others, the game goes on.
        if (!IsOver && Players.All(p => p.Id == playerId)) IsOver = true;
    }

    private void Win(Guid playerId)
    {
        WinnerId = playerId;
        IsOver = true;
    }

    private void RequirePlaying(Guid playerId)
    {
        if (IsOver) throw new InvalidOperationException("The game is over.");
        if (Players.All(p => p.Id != playerId)) throw new InvalidOperationException("You are not in this game.");
    }

    private string NameOf(Guid id) => Players.First(p => p.Id == id).Name;

    // ---------------------------------------------------------------- matching

    public bool IsSecret(string guess)
    {
        var g = Normalize(guess);
        return Names().Any(n => n == g || Singular(n) == Singular(g));
    }

    /// <summary>Whether a question mentions the secret as whole words.</summary>
    public bool NamesSecret(string question)
    {
        var words = " " + Normalize(question) + " ";
        return Names().Any(n => words.Contains(" " + n + " ") || words.Contains(" " + Singular(n) + " ") || words.Contains(" " + n + "s "));
    }

    private IEnumerable<string> Names() => Secret.Aliases.Append(Secret.Name).Select(Normalize).Where(n => n.Length > 0);

    /// <summary>Lower case, no accents or punctuation, no leading "a / an / the", single spaces.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        var s = Spaces().Replace(sb.ToString(), " ").Trim();
        s = Articles().Replace(s, "");
        return s;
    }

    private static string Singular(string s) => s.EndsWith("es") && s.Length > 4 ? s[..^2] : s.EndsWith('s') && s.Length > 3 ? s[..^1] : s;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(a|an|the|it s|its|is it|it is)\s+")]
    private static partial Regex Articles();

    // ---------------------------------------------------------------- the secrets

    public static readonly TwentyQSecret[] Secrets =
    [
        new("penguin", "animal"), new("giraffe", "animal"), new("octopus", "animal"), new("bee", "animal", "honeybee", "bumblebee"),
        new("kangaroo", "animal"), new("owl", "animal"), new("dolphin", "animal"), new("snail", "animal"), new("camel", "animal"),
        new("shark", "animal"), new("parrot", "animal"), new("bat", "animal"), new("spider", "animal"), new("elephant", "animal"),
        new("umbrella", "object"), new("toothbrush", "object"), new("piano", "object", "keyboard"), new("candle", "object"),
        new("bicycle", "object", "bike"), new("mirror", "object"), new("pillow", "object"), new("scissors", "object", "pair of scissors"),
        new("telescope", "object"), new("backpack", "object", "rucksack", "schoolbag"), new("key", "object"), new("guitar", "object"),
        new("clock", "object", "watch"), new("ladder", "object"), new("kite", "object"), new("dice", "object", "die"),
        new("pizza", "food"), new("banana", "food"), new("popcorn", "food"), new("sushi", "food"), new("chocolate", "food"),
        new("watermelon", "food"), new("pancake", "food", "pancakes", "crepe"), new("honey", "food"), new("ice cream", "food", "icecream", "gelato"),
        new("lemon", "food"), new("egg", "food"), new("cheese", "food"),
        new("volcano", "place or nature"), new("lighthouse", "place or nature"), new("desert", "place or nature"),
        new("rainbow", "place or nature"), new("moon", "place or nature", "the moon"), new("island", "place or nature"),
        new("library", "place or nature"), new("airport", "place or nature"), new("castle", "place or nature"),
        new("waterfall", "place or nature"), new("snowman", "place or nature"), new("cave", "place or nature"),
        new("firefighter", "job", "fireman", "firewoman"), new("astronaut", "job", "cosmonaut", "spaceman"), new("chef", "job", "cook"),
        new("pilot", "job"), new("dentist", "job"), new("magician", "job", "wizard"), new("lifeguard", "job"), new("farmer", "job"),
    ];
}
