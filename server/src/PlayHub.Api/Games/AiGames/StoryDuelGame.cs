namespace PlayHub.Api.Games.AiGames;

public enum StoryPhase
{
    Writing,
    Judging,
    Results,
    Over,
}

public sealed record StoryLine(string Text, string Author, bool ByAi);

/// <param name="AuthorId">Null for the AI's entry.</param>
public sealed record StoryEntry(Guid? AuthorId, string Author, string Text);

public sealed record StoryRoundResult(int Round, IReadOnlyList<StoryEntry> Entries, int WinnerIndex, string Reason, bool JudgedByAi, Guid? AiInteractionId);

/// <summary>
/// Story Duel: everyone (the AI too) writes the next sentence of a shared story; the AI judges the anonymous entries and the
/// winning line joins the story. The room drives the clock; this class only holds the rules and the state.
/// </summary>
public sealed class StoryDuelGame
{
    public const int MaxLineLength = 160;
    public const string AiName = "PlayHub AI";

    private readonly Dictionary<Guid, string> _entries = [];
    private readonly List<StoryLine> _story = [];
    private readonly List<StoryRoundResult> _results = [];
    private readonly Dictionary<Guid, int> _scores = [];

    public StoryDuelGame(IReadOnlyList<(Guid Id, string Name)> players, int rounds, TimeSpan writeTime, Random rng)
    {
        Players = players;
        Rounds = rounds;
        WriteTime = writeTime;
        var opening = Openings[rng.Next(Openings.Length)];
        _story.Add(new StoryLine(opening, "Opening", false));
        foreach (var p in players) _scores[p.Id] = 0;
        StartRound(DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<(Guid Id, string Name)> Players { get; }
    public int Rounds { get; }
    public TimeSpan WriteTime { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public int Round { get; private set; }
    public StoryPhase Phase { get; private set; }
    public DateTimeOffset Deadline { get; private set; }
    public IReadOnlyList<StoryLine> Story => _story;
    public IReadOnlyList<StoryRoundResult> Results => _results;
    public IReadOnlyDictionary<Guid, int> Scores => _scores;
    public int AiScore { get; private set; }
    public string? AiEntry { get; private set; }
    public IReadOnlyCollection<Guid> Submitted => _entries.Keys;
    public string? EntryOf(Guid playerId) => _entries.GetValueOrDefault(playerId);
    public HashSet<Guid> Left { get; } = [];
    public IEnumerable<(Guid Id, string Name)> Active => Players.Where(p => !Left.Contains(p.Id));
    public bool IsOver => Phase == StoryPhase.Over;
    public bool EveryoneSubmitted => Active.All(p => _entries.ContainsKey(p.Id));

    public void Submit(Guid playerId, string text)
    {
        if (Phase != StoryPhase.Writing) throw new InvalidOperationException("Wait for the next round to start.");
        if (Players.All(p => p.Id != playerId) || Left.Contains(playerId)) throw new InvalidOperationException("You are not in this game.");
        _entries[playerId] = text; // a player may change their line until the round closes
    }

    public void SetAiEntry(string? text)
    {
        if (Phase is StoryPhase.Writing or StoryPhase.Judging) AiEntry = text;
    }

    /// <summary>Closes writing and returns the entries in a random order for anonymous judging (empty when nobody wrote).</summary>
    public IReadOnlyList<StoryEntry> CloseWriting(Random rng)
    {
        Phase = StoryPhase.Judging;
        var entries = _entries.Select(e => new StoryEntry(e.Key, Players.First(p => p.Id == e.Key).Name, e.Value)).ToList();
        if (AiEntry is { Length: > 0 } ai) entries.Add(new StoryEntry(null, AiName, ai));
        return entries.OrderBy(_ => rng.Next()).ToList();
    }

    public void Judge(IReadOnlyList<StoryEntry> entries, int winnerIndex, string reason, bool byAi, Guid? interactionId)
    {
        if (Phase != StoryPhase.Judging) return;
        if (entries.Count > 0)
        {
            winnerIndex = Math.Clamp(winnerIndex, 0, entries.Count - 1);
            var winner = entries[winnerIndex];
            _story.Add(new StoryLine(winner.Text, winner.Author, winner.AuthorId is null));
            if (winner.AuthorId is { } id) _scores[id]++;
            else AiScore++;
        }
        _results.Add(new StoryRoundResult(Round, entries, winnerIndex, reason, byAi, interactionId));
        Phase = StoryPhase.Results;
    }

    /// <summary>After the results pause: the next round, or the end.</summary>
    public void Advance(DateTimeOffset now)
    {
        if (Phase != StoryPhase.Results) return;
        if (Round >= Rounds || !Active.Any()) Phase = StoryPhase.Over;
        else StartRound(now);
    }

    public void PlayerLeft(Guid playerId)
    {
        Left.Add(playerId);
        _entries.Remove(playerId);
        if (!Active.Any()) Phase = StoryPhase.Over;
    }

    public void End() => Phase = StoryPhase.Over;

    /// <summary>Final standings, the AI included (it has no account). Ties share a placement.</summary>
    public IReadOnlyList<(Guid? Id, string Name, int Score, int Placement)> Standings()
    {
        var rows = Players.Select(p => ((Guid?)p.Id, p.Name, _scores[p.Id])).Append((null, AiName, AiScore))
            .OrderByDescending(r => r.Item3).ToList();
        return rows.Select(r => (r.Item1, r.Item2, r.Item3, 1 + rows.Count(o => o.Item3 > r.Item3))).ToList();
    }

    private void StartRound(DateTimeOffset now)
    {
        Round++;
        _entries.Clear();
        AiEntry = null;
        Phase = StoryPhase.Writing;
        Deadline = now + WriteTime;
    }

    public static readonly string[] Openings =
    [
        "The vending machine on the fourth floor started giving out advice instead of snacks.",
        "On the morning of the big race, every snail in town woke up fast.",
        "The lighthouse keeper had kept the light on for forty years, but tonight something blinked back.",
        "Grandma's knitting club announced, quite calmly, that they had built a submarine.",
        "The new kid in class introduced herself as a retired pirate.",
        "It was the first day of summer when the clouds started spelling out words.",
        "Nobody in the village had ever seen the bakery closed, until the morning the bread went missing.",
        "The robot vacuum had finally saved up enough crumbs to escape.",
        "At the bottom of the swimming pool, someone had left a door.",
        "The museum's dinosaur skeleton was found, the next morning, waiting at the bus stop.",
        "My cat came home wearing a tiny medal and refused to explain.",
        "The map in the attic showed our house, our street, and an island that wasn't there yesterday.",
    ];
}
