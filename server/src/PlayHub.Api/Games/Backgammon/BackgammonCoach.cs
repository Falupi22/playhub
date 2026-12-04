using PlayHub.Api.Data;
using PlayHub.Api.Ai;
using PlayHub.Api.Games.Bots;

namespace PlayHub.Api.Games.Backgammon;

/// <param name="AiInteractionId">Set when the explanation came from the AI model, so the player can rate it.</param>
public sealed record BgHint(string Text, string Notation, IReadOnlyList<BgMove> Moves, bool FromAi, Guid? AiInteractionId = null);

/// <summary>
/// "Ask the coach": the engine picks the best play (always legal), and the AI model explains it in plain words.
/// Without a model the explanation is built from the same facts with a template.
/// </summary>
public sealed class BackgammonCoach(AiGateway ai, ILogger<BackgammonCoach> logger)
{
    private const string SystemPrompt =
        "You are a friendly backgammon coach for beginners. Explain why the suggested play is good in at most two short sentences. " +
        "Use only the facts you are given, keep the move notation exactly as written, and do not suggest a different play. " +
        "Plain text, no lists, no markdown.";

    public async Task<BgHint> HintAsync(BackgammonBoard board, BgColor me, IReadOnlyList<int> dice, CancellationToken ct, AiContext? context = null)
    {
        var ranked = BackgammonAi.RankPlays(board, me, dice);
        if (ranked.Count == 0 || ranked[0].Moves.Count == 0)
            return new BgHint("There is no legal move with these dice. End your turn.", "", [], false);

        var best = ranked[0];
        var facts = Facts(board, best, me, ranked.Count > 1 ? ranked[1] : null);
        var template = $"Play {facts.Notation}. {Capitalize(string.Join(", and ", facts.Reasons))}.";

        Guid? attempted = null; // the AI log entry, also when the answer was rejected (the test bench scores it)
        if (ai.IsEnabled)
        {
            var user = $"Dice: {string.Join(" and ", dice)}\nSuggested play: {facts.Notation}\nFacts:\n- " + string.Join("\n- ", facts.Reasons);
            var answer = await ai.CompleteAsync(new LlmRequest(AiFeature.CoachHint, SystemPrompt, user, MaxTokens: 120, Temperature: 0.4, Context: context), ct);
            attempted = answer.InteractionId;
            var reply = BotChatWorker.Clean(answer.Text);
            if (reply is not null && MentionsPlay(reply, facts.Notation))
                return new BgHint(reply, facts.Notation, best.Moves, true, answer.InteractionId);
            if (answer.Text is not null)
            {
                logger.LogDebug("Coach reply ignored (did not mention the play): {Reply}", reply);
                await ai.MarkAsync(answer.InteractionId, AiOutcome.Rejected, $"did not mention the suggested play {facts.Notation}");
            }
        }
        return new BgHint(template, facts.Notation, best.Moves, false, attempted);
    }

    /// <summary>The check that keeps the model honest: its explanation must name the engine's first move.</summary>
    public static bool MentionsPlay(string reply, string notation) =>
        reply.Contains(notation.Split(' ')[0].TrimEnd('*'), StringComparison.Ordinal);

    private sealed record PlayFacts(string Notation, List<string> Reasons);

    private static PlayFacts Facts(BackgammonBoard before, BgPlay play, BgColor me, BgPlay? runnerUp)
    {
        // Replay the moves to get hit markers for the notation.
        var replay = before.Clone();
        var steps = play.Moves.Select(m => (m, replay.Apply(me, m))).ToList();
        var notation = BackgammonBoard.Notation(me, steps);
        var after = play.Result;
        var reasons = new List<string>();

        if (play.Hits > 0) reasons.Add(play.Hits == 1 ? "it hits an opponent checker and sends it to the bar" : $"it hits {play.Hits} opponent checkers");

        var made = Enumerable.Range(0, BackgammonBoard.Points)
            .Where(i => after.Count(me, i) >= 2 && before.Count(me, i) < 2)
            .Select(i => BackgammonBoard.PipOf(me, i))
            .OrderBy(p => p)
            .ToList();
        if (made.Count > 0) reasons.Add($"it makes your {string.Join(" and ", made.Select(p => $"{p}-point"))}{(made.Any(p => p <= 6) ? " in your home board" : "")}");

        var borneOff = after.OffCount(me) - before.OffCount(me);
        if (borneOff > 0) reasons.Add($"it bears off {borneOff} checker{(borneOff > 1 ? "s" : "")}");

        if (BackgammonAi.HasContact(after))
        {
            var blots = Enumerable.Range(0, BackgammonBoard.Points).Count(i => after.Count(me, i) == 1);
            reasons.Add(blots == 0 ? "it leaves no single checkers that can be hit" : $"it leaves {blots} single checker{(blots > 1 ? "s" : "")} that could be hit");
        }
        else
        {
            reasons.Add($"the race is on: your pip count is {after.PipCount(me)} against {after.PipCount(BackgammonBoard.Other(me))}");
        }

        if (runnerUp is not null && runnerUp.Score > play.Score - 1)
            reasons.Add("it is a close call with the next best option");
        return new PlayFacts(notation, reasons);
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
